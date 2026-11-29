using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;
using ModTranslator.Domain.Plugins;
using ModTranslator.Formats.Exchange.Formats;
using ModTranslator.Persistence.Sqlite;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Tests;

public sealed class Phase2FormatsAndAuditTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"mt_p2_test_{Guid.NewGuid():N}");

    public Phase2FormatsAndAuditTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public async Task FomodXmlFormatPlugin_ExtractsAndPatchesSurgically_PreservingFilesAndConditions()
    {
        string xmlPath = Path.Combine(_tempDir, "ModuleConfig.xml");
        File.WriteAllText(xmlPath, """
            <?xml version="1.0" encoding="utf-8"?>
            <config>
              <moduleName>Northern Companions</moduleName>
              <installSteps order="Explicit">
                <installStep name="Select Edition">
                  <optionalFileGroups>
                    <group name="Main Plugin" type="SelectExactlyOne">
                      <plugins>
                        <plugin name="Standard Version">
                          <description>Installs the base plugin with balanced stats.</description>
                          <files><file source="Main.esp" destination="Main.esp" priority="0" /></files>
                        </plugin>
                      </plugins>
                    </group>
                  </optionalFileGroups>
                </installStep>
              </installSteps>
            </config>
            """);

        FomodXmlFormatPlugin plugin = new();
        Assert.True(plugin.CanHandle(xmlPath, ReadOnlySpan<byte>.Empty));
        FormatExtractionResult res = await plugin.ExtractAsync(xmlPath, new FormatReadOptions());
        Assert.Equal(ContainerKind.FomodXml, res.ContainerKind);
        Assert.Equal(5, res.Units.Count);

        Dictionary<string, string> edits = res.Units.ToDictionary(
            u => u.StableUnitKey,
            u => u.SourceText switch
            {
                "Northern Companions" => "Compañeros del Norte",
                "Select Edition" => "Seleccionar Edición",
                "Main Plugin" => "Plugin Principal",
                "Standard Version" => "Versión Estándar",
                _ => "Instala el plugin base con estadísticas equilibradas."
            });

        string outPath = Path.Combine(_tempDir, "ModuleConfig.es.xml");
        FormatWriteResult writeRes = await plugin.WritePatchedCopyAsync(xmlPath, outPath, edits, new FormatWriteOptions());
        Assert.Equal(5, writeRes.WrittenUnitCount);

        string patched = File.ReadAllText(outPath);
        Assert.Contains("Compañeros del Norte", patched);
        Assert.Contains("Seleccionar Edición", patched);
        Assert.Contains("source=\"Main.esp\"", patched); // <files> untouched!
    }

    [Fact]
    public async Task StructuredJsonXmlFormatPlugin_ExtractsAndPatchesMcmHelperJson_PreservingTechnicalKeys()
    {
        string jsonPath = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(jsonPath, """
            {
              "modName": "SampleMod",
              "displayName": "Sample Mod Settings",
              "minMcmVersion": 2,
              "content": [
                {
                  "id": "toggle_voice",
                  "type": "toggle",
                  "text": "Enable Follower Banter",
                  "help": "Allows companions to speak near cities."
                }
              ]
            }
            """);

        StructuredJsonXmlFormatPlugin plugin = new();
        FormatExtractionResult res = await plugin.ExtractAsync(jsonPath, new FormatReadOptions());
        Assert.Equal(ContainerKind.McmJson, res.ContainerKind);
        Assert.Equal(3, res.Units.Count);
        Assert.DoesNotContain(res.Units, u => u.SourceText == "SampleMod" || u.SourceText == "toggle_voice");

        Dictionary<string, string> edits = new()
        {
            [res.Units.First(u => u.SourceText == "Sample Mod Settings").StableUnitKey] = "Ajustes del Mod de Prueba",
            [res.Units.First(u => u.SourceText == "Enable Follower Banter").StableUnitKey] = "Activar diálogos de seguidores"
        };

        string outPath = Path.Combine(_tempDir, "config.es.json");
        await plugin.WritePatchedCopyAsync(jsonPath, outPath, edits, new FormatWriteOptions());
        string patched = File.ReadAllText(outPath);
        Assert.Contains("Ajustes del Mod de Prueba", patched);
        Assert.Contains("Activar diálogos de seguidores", patched);
        Assert.Contains("\"id\": \"toggle_voice\"", patched);
    }

    [Fact]
    public void DsdJsonImporter_AndRereadingOverlay_LoadAndAdoptCleanly()
    {
        string dsdPath = Path.Combine(_tempDir, "SampleMod.json");
        File.WriteAllText(dsdPath, """
            [
              { "form_id": "0x012EB7|Skyrim.esm", "type": "WEAP FULL", "index": 0, "string": "Espada de hierro (DSD)" }
            ]
            """);

        Assert.True(DsdJsonImporter.IsDsdJsonFile(dsdPath));
        IReadOnlyList<DsdImportedEntry> parsed = DsdJsonImporter.ReadFile(dsdPath);
        Assert.Single(parsed);
        Assert.Equal("Skyrim.esm:012EB7|WEAP|FULL|0", parsed[0].StableUnitKey);

        string dbPath = Path.Combine(_tempDir, "reread.locproj");
        using LocProjStore store = new(dbPath);
        store.EnsureProject("p1", "Reread Test", "skyrimse", "en", "es");
        long b1 = store.EnsureBranch("p1", "main", "Main", "1.0", isPrimary: true);
        store.ImportContainerBundle(b1, "SampleMod.esp", ContainerKind.Esp, 100, "sha", 0, [],
        [
            new ExtractedTranslationUnit("Skyrim.esm:012EB7|WEAP|FULL|0", "Skyrim.esm:012EB7", "WEAP", "IronSword", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "h1", null, null, null, null)
        ], [], []);

        Dictionary<string, string> byKey = parsed.ToDictionary(e => e.StableUnitKey, e => e.TranslatedText);
        int loaded = store.LoadRereadingReference("main", byKey);
        Assert.Equal(1, loaded);

        TranslationUnitRowDto before = store.QueryUnitsPage(new UnitQueryFilter("main")).Rows[0];
        Assert.Equal(string.Empty, before.TargetText);
        Assert.Equal("Espada de hierro (DSD)", before.RereadingText);

        TranslationUnitRowDto adopted = store.AdoptRereadingText("main", before.UnitId, approve: true);
        Assert.Equal("Espada de hierro (DSD)", adopted.TargetText);
        Assert.Equal(HitlState.Approved, adopted.HitlState);
    }

    [Fact]
    public void ConsistencyAuditorAndReplacementMatrix_DetectConflictsUnifyAndRespectLocks()
    {
        string dictPath = Path.Combine(_tempDir, "base.locdict");
        using (LocDictStore d = LocDictStore.OpenOrCreate(dictPath, "skyrim-es", "Skyrim ES", tierKind: DictionaryTierKind.OfficialBase))
        {
            d.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha",
            [
                new DictionaryEntryInput("Skyrim.esm:012EB7", "WEAP", "FULL", SemanticDomain.Items, "Iron Sword", "Espada de hierro")
            ]);
        }

        string dbPath = Path.Combine(_tempDir, "audit.locproj");
        using LocProjStore store = new(dbPath);
        store.EnsureProject("p2", "Multi-Mod Audit", "skyrimse", "en", "es");
        long b1 = store.EnsureBranch("p2", "main", "Main", "1.0", isPrimary: true);

        store.ImportContainerBundle(b1, "ModA.esp", ContainerKind.Esp, 100, "shaA", 0, [],
        [
            new ExtractedTranslationUnit("ModA.esp:012EB7|WEAP|FULL|0", "Skyrim.esm:012EB7", "WEAP", "IronSwordA", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "h1", null, null, null, null),
            new ExtractedTranslationUnit("ModA.esp:000900|MISC|FULL|0", "ModA.esp:000900", "MISC", "TokenA", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Silver Coin", "h2", null, null, null, null)
        ], [], []);
        store.ImportContainerBundle(b1, "ModB.esp", ContainerKind.Esp, 100, "shaB", 0, [],
        [
            new ExtractedTranslationUnit("ModB.esp:012EB7|WEAP|FULL|0", "Skyrim.esm:012EB7", "WEAP", "IronSwordB", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "h1", null, null, null, null),
            new ExtractedTranslationUnit("ModB.esp:000901|MISC|FULL|0", "ModB.esp:000901", "MISC", "TokenB", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Silver Coin", "h2", null, null, null, null)
        ], [], []);

        List<TranslationUnitRowDto> rows = store.QueryUnitsPage(new UnitQueryFilter("main", 0, 50)).Rows.ToList();
        long uA1 = rows.First(r => r.Edid == "IronSwordA").UnitId;
        long uB1 = rows.First(r => r.Edid == "IronSwordB").UnitId;
        long uA2 = rows.First(r => r.Edid == "TokenA").UnitId;
        long uB2 = rows.First(r => r.Edid == "TokenB").UnitId;

        store.SaveHumanEdit("main", uA1, "Espada de hierro", "", approve: false);
        store.SaveHumanEdit("main", uB1, "Sable  de  hierro", "", approve: false); // diverges from ModA AND from official Skyrim.esm!
        store.SaveHumanEdit("main", uA2, "Moneda de plata", "", approve: false);
        store.SaveHumanEdit("main", uB2, "Pieza de plata", "", approve: true);
        store.TransitionHitlState("main", uB2, HitlState.Locked); // LOCKED must be respected!

        StackedDictionarySnapshot baseSnap = StackedDictionarySnapshot.Build([new ActiveDictionaryRef("skyrim-es", dictPath, true, 1, DictionaryTierKind.OfficialBase)]);
        ConsistencyAuditReport report = store.AuditBranchConsistency("main", baseSnap);
        Assert.Equal(1, report.FormKeyConflictCount);
        Assert.Equal(2, report.SourceTextConflictCount);
        Assert.Equal(1, report.OfficialDivergenceCount);

        // Unify Token conflict -> LOCKED uB2 MUST be skipped
        (int unified, int skippedLocked) = store.UnifyConsistencyConflict("main", [uA2, uB2], "Moneda de plata");
        Assert.Equal(0, unified);
        Assert.Equal(1, skippedLocked);

        // Replacement Matrix dry-run & commit collapses double spaces in uB1
        ReplacementMatrixPreset preset = new("clean", "Clean Spaces", "", "Test",
        [
            new ReplacementMatrixRule("Collapse", true, "  +", " ", IsRegex: true),
            new ReplacementMatrixRule("Sable->Espada", true, "Sable", "Espada", IsRegex: false, DomainFilter: "ITEMS")
        ]);
        ReplacementMatrixResult dry = store.ApplyReplacementMatrix("main", preset, dryRun: true);
        Assert.Equal(1, dry.ModifiedCount);
        Assert.Equal("Espada de hierro", dry.Previews[0].AfterText);

        ReplacementMatrixResult applied = store.ApplyReplacementMatrix("main", preset, dryRun: false);
        Assert.Equal(1, applied.ModifiedCount);
        Assert.Equal("Espada de hierro", store.QueryUnitsPage(new UnitQueryFilter("main")).Rows.First(r => r.UnitId == uB1).TargetText);
    }
}
