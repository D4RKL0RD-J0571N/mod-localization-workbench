using System.Text.Json;
using ModTranslator.AiGateway;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Tests;

public sealed class DictionaryCascadeTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"mt_dict_test_{Guid.NewGuid():N}");

    public DictionaryCascadeTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { /* ignore */ }
    }

    [Fact]
    public void CascadeN1ToN3_DisambiguatesDomainsAndRespectsPriority()
    {
        string baseDictPath = Path.Combine(_tempDir, "base.locdict");
        using (LocDictStore store = LocDictStore.OpenOrCreate(baseDictPath, "skyrim-base", "Skyrim Base", tierKind: DictionaryTierKind.OfficialBase))
        {
            store.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha1",
            [
                new DictionaryEntryInput("Skyrim.esm:00012EB7", "WEAP", "FULL", SemanticDomain.Items, "Iron Sword", "Espada de hierro", 1.0),
                new DictionaryEntryInput("Skyrim.esm:00033333", "CELL", "FULL", SemanticDomain.Places, "Mark", "La Marca", 1.0),
                new DictionaryEntryInput("Skyrim.esm:00044444", "MISC", "FULL", SemanticDomain.Items, "Mark", "Sello", 1.0)
            ]);
        }

        StackedDictionarySnapshot snap = StackedDictionarySnapshot.Build([new ActiveDictionaryRef("skyrim-base", baseDictPath, true, 1, DictionaryTierKind.OfficialBase)]);
        StackedDictionaryMatcher matcher = new(snap);

        // N1 Exact Identity
        CascadeMatchResult n1 = matcher.EvaluateUnit(1, "Skyrim.esm:00012EB7", "WEAP", "FULL", "Iron Sword", DictionaryRigorConfig.Conservative);
        Assert.Equal(CascadeMatchLevel.N1ExactIdentity, n1.Level);
        Assert.Equal("Espada de hierro", n1.ProposedTargetText);
        Assert.True(n1.ConfidencePct >= 99.0);
        Assert.True(n1.EligibleForAutoFill);

        // N2 Domain-specific disambiguation (PLACES vs ITEMS for identical source "Mark")
        CascadeMatchResult n2Place = matcher.EvaluateUnit(2, "CustomMod.esp:000801", "CELL", "FULL", "Mark", DictionaryRigorConfig.Balanced);
        CascadeMatchResult n2Item = matcher.EvaluateUnit(3, "CustomMod.esp:000802", "WEAP", "FULL", "Mark", DictionaryRigorConfig.Balanced);
        Assert.Equal(CascadeMatchLevel.N2ExactDomain, n2Place.Level);
        Assert.Equal("La Marca", n2Place.ProposedTargetText);
        Assert.Equal(CascadeMatchLevel.N2ExactDomain, n2Item.Level);
        Assert.Equal("Sello", n2Item.ProposedTargetText);

        // N3 Cross-domain fallback when queried from an unseen domain (MAGIC_PERKS)
        CascadeMatchResult n3 = matcher.EvaluateUnit(4, "CustomMod.esp:000803", "SPEL", "FULL", "Iron Sword", DictionaryRigorConfig.Balanced);
        Assert.Equal(CascadeMatchLevel.N3ExactGlobal, n3.Level);
        Assert.Equal("Espada de hierro", n3.ProposedTargetText);
        Assert.True(n3.ConfidencePct < n2Item.ConfidencePct);
    }

    [Fact]
    public void CascadeN4_PreservesSignsAndTags_AndBlocksReorderedMultiNumbers()
    {
        string dictPath = Path.Combine(_tempDir, "n4.locdict");
        using (LocDictStore store = LocDictStore.OpenOrCreate(dictPath, "n4-dict", "N4 Test", tierKind: DictionaryTierKind.OfficialBase))
        {
            store.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha",
            [
                new DictionaryEntryInput("Skyrim.esm:001", "MGEF", "DNAM", SemanticDomain.MagicPerks, "+25% Fire Resistance", "+25% de resistencia al fuego"),
                new DictionaryEntryInput("Skyrim.esm:002", "MGEF", "DNAM", SemanticDomain.MagicPerks, "Restore 10 Health for 5 seconds", "Restaura 10 de salud durante 5 segundos"),
                new DictionaryEntryInput("Skyrim.esm:003", "MGEF", "DNAM", SemanticDomain.MagicPerks, "Drain 10 Stamina over 5 seconds", "Durante 5 segundos drena 10 de aguante"),
                new DictionaryEntryInput("Skyrim.esm:004", "MGEF", "DNAM", SemanticDomain.MagicPerks, "Deals <mag> fire damage for 3 seconds", "Inflige <mag> de daño por fuego durante 3 segundos")
            ]);
        }

        StackedDictionarySnapshot snap = StackedDictionarySnapshot.Build([new ActiveDictionaryRef("n4-dict", dictPath, true, 1)]);
        StackedDictionaryMatcher matcher = new(snap);

        // Positive sign matches positive sign and substitutes exact value
        CascadeMatchResult okPos = matcher.EvaluateUnit(1, "Mod.esp:001", "MGEF", "DNAM", "+15% Fire Resistance", DictionaryRigorConfig.Balanced);
        Assert.Equal(CascadeMatchLevel.N4Structural, okPos.Level);
        Assert.Equal("+15% de resistencia al fuego", okPos.ProposedTargetText);
        Assert.True(okPos.EligibleForAutoFill);

        // Negative sign MUST NOT collide with positive skeleton
        CascadeMatchResult negNoCollision = matcher.EvaluateUnit(2, "Mod.esp:002", "MGEF", "DNAM", "-15% Fire Resistance", DictionaryRigorConfig.Balanced);
        Assert.NotEqual(CascadeMatchLevel.N4Structural, negNoCollision.Level);

        // Multi-number in identical positional order succeeds safely
        CascadeMatchResult okMulti = matcher.EvaluateUnit(3, "Mod.esp:003", "MGEF", "DNAM", "Restore 40 Health for 12 seconds", DictionaryRigorConfig.Balanced);
        Assert.Equal(CascadeMatchLevel.N4Structural, okMulti.Level);
        Assert.Equal("Restaura 40 de salud durante 12 segundos", okMulti.ProposedTargetText);
        Assert.True(okMulti.EligibleForAutoFill);

        // Multi-number reordered in target MUST degrade and block auto-fill!
        CascadeMatchResult blockedReordered = matcher.EvaluateUnit(4, "Mod.esp:004", "MGEF", "DNAM", "Drain 30 Stamina over 9 seconds", DictionaryRigorConfig.Balanced);
        Assert.Equal(CascadeMatchLevel.N4Structural, blockedReordered.Level);
        Assert.False(blockedReordered.EligibleForAutoFill);
        Assert.Equal("N4_REORDERED_OR_SIGN_DRIFT", blockedReordered.BlockedReason);

        // Engine tag preserved verbatim alongside numeric slot
        CascadeMatchResult okTag = matcher.EvaluateUnit(5, "Mod.esp:005", "MGEF", "DNAM", "Deals <mag> fire damage for 8 seconds", DictionaryRigorConfig.Balanced);
        Assert.Equal(CascadeMatchLevel.N4Structural, okTag.Level);
        Assert.Equal("Inflige <mag> de daño por fuego durante 8 segundos", okTag.ProposedTargetText);
        Assert.True(okTag.EligibleForAutoFill);
    }

    [Fact]
    public void BoundedN5AndTrigram_ExcludeProseStopwordsAndNeverOverwriteTarget()
    {
        string dictPath = Path.Combine(_tempDir, "n5.locdict");
        string longBookBody = string.Join(' ', Enumerable.Repeat("Ancient chronicles of the northern mountains and forgotten kings.", 8));
        Assert.True(longBookBody.Length > 256);

        using (LocDictStore store = LocDictStore.OpenOrCreate(dictPath, "n5-dict", "N5 Test", tierKind: DictionaryTierKind.OfficialBase))
        {
            store.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha",
            [
                new DictionaryEntryInput("Skyrim.esm:010", "LCTN", "FULL", SemanticDomain.Places, "Whiterun", "Carrera Blanca"),
                new DictionaryEntryInput("Skyrim.esm:011", "WEAP", "FULL", SemanticDomain.Items, "Elven", "Élfica"),
                new DictionaryEntryInput("Skyrim.esm:012", "WEAP", "FULL", SemanticDomain.Items, "Longsword", "Espada larga"),
                new DictionaryEntryInput("Skyrim.esm:013", "MISC", "FULL", SemanticDomain.Items, "of", "de"), // stopword 1-gram must be filtered!
                new DictionaryEntryInput("Skyrim.esm:014", "INFO", "NAM1", SemanticDomain.DialogueQuests, "I think you should go now.", "Creo que deberías irte ahora."),
                new DictionaryEntryInput("Skyrim.esm:015", "BOOK", "DESC", SemanticDomain.DialogueQuests, longBookBody, "Crónicas antiguas.")
            ]);

            // Trigram MUST exclude BOOK:DESC > 256 chars (5 short entries indexed, not 6)
            Assert.Equal(5, store.GetTrigramRowCount());
            // Term stats MUST only include Whiterun, Elven, Longsword (excluded: stopword 'of', DIALOGUE_QUESTS, BOOK:DESC)
            Assert.Equal(3, store.GetMetadata().TermStatCount);
        }

        StackedDictionarySnapshot snap = StackedDictionarySnapshot.Build([new ActiveDictionaryRef("n5-dict", dictPath, true, 1)]);
        StackedDictionaryMatcher matcher = new(snap);

        CascadeMatchResult n5 = matcher.EvaluateUnit(10, "Mod.esp:900", "WEAP", "FULL", "Elven Longsword of Whiterun", DictionaryRigorConfig.Exploratory);
        Assert.Equal(CascadeMatchLevel.N5SubSegment, n5.Level);
        Assert.Null(n5.ProposedTargetText);
        Assert.False(n5.EligibleForAutoFill);
        Assert.Equal("N5_HINT_ONLY_GRAMMAR_GUARD", n5.BlockedReason);
        Assert.Contains(n5.SubSegmentHints, h => h.SourceTerm == "Whiterun" && h.TargetTerm == "Carrera Blanca" && h.Domain == SemanticDomain.Places);
        Assert.Contains(n5.SubSegmentHints, h => h.SourceTerm == "Elven" && h.TargetTerm == "Élfica");
        Assert.Contains(n5.SubSegmentHints, h => h.SourceTerm == "Longsword" && h.TargetTerm == "Espada larga");
        Assert.DoesNotContain(n5.SubSegmentHints, h => h.SourceTerm.Equals("of", StringComparison.OrdinalIgnoreCase));

        // Verify N5 -> N6 system prompt injection & deduplication against project glossary
        IReadOnlyList<SubSegmentTermHint> canonical = matcher.ExtractCanonicalTermsForBatch([("WEAP", "FULL", "Elven Longsword of Whiterun")]);
        GlossaryTermDto[] glossary = [new GlossaryTermDto(1, "Whiterun", "Carrera Blanca (Glosario)", "CASE_INSENSITIVE", GlossaryTermKind.Preferred, "FEM", "GLOBAL", "")];
        string prompt = AiBatchCoordinator.BuildSystemPrompt("en", "es", glossary, canonical);
        Assert.Contains("Whiterun => Carrera Blanca (Glosario)", prompt);
        Assert.DoesNotContain("[PLACES] Whiterun =>", prompt); // deduplicated in favor of project glossary!
        Assert.Contains("[ITEMS] Longsword => Espada larga", prompt);
    }

    [Fact]
    public void ApplyCascadeAndMcpTools_RespectHitlGuardAndExposeDictionaryHints()
    {
        string dictPath = Path.Combine(_tempDir, "canon.locdict");
        using (LocDictStore d = LocDictStore.OpenOrCreate(dictPath, "canon-es", "Canon ES", tierKind: DictionaryTierKind.OfficialBase))
        {
            d.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha",
            [
                new DictionaryEntryInput("Skyrim.esm:00012EB7", "WEAP", "FULL", SemanticDomain.Items, "Iron Sword", "Espada de hierro"),
                new DictionaryEntryInput("Skyrim.esm:0001397E", "LCTN", "FULL", SemanticDomain.Places, "Whiterun", "Carrera Blanca")
            ]);
        }

        string dbPath = Path.Combine(_tempDir, "test.locproj");
        using LocProjStore proj = new(dbPath);
        proj.EnsureProject("p1", "Test Mod", "skyrimse", "en", "es");
        long branchId = proj.EnsureBranch("p1", "v1", "v1", "1.0", isPrimary: true);

        proj.ImportContainerBundle(branchId, "Sample.esp", ContainerKind.Esp, 100, "sha", 0, [],
        [
            new ExtractedTranslationUnit("Sample.esp:00012EB7|WEAP|FULL|0", "Skyrim.esm:00012EB7", "WEAP", "IronSword", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "h1", null, null, null, null),
            new ExtractedTranslationUnit("Sample.esp:00000900|WEAP|FULL|0", "Sample.esp:000900", "WEAP", "ProtectedSword", "FULL", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Iron Sword", "h1", null, null, null, null),
            new ExtractedTranslationUnit("Sample.esp:00000901|INFO|NAM1|0", "Sample.esp:000901", "INFO", "Greet01", "NAM1", 0, StringTableKind.None, null, null, PexSafetyTier.Na, "Travel safely to Whiterun.", "h2", null, null, null, null)
        ], [], []);

        // Approve the second unit so HITL_GUARD must protect it
        UnitPageResult initial = proj.QueryUnitsPage(new UnitQueryFilter("v1", 0, 50));
        long protectedId = initial.Rows.First(r => r.Edid == "ProtectedSword").UnitId;
        proj.SaveHumanEdit("v1", protectedId, "Mi Espada Aprobada", "", approve: true);

        ActiveDictionaryRef[] stack = [new ActiveDictionaryRef("canon-es", dictPath, true, 1, DictionaryTierKind.OfficialBase)];
        StackedDictionaryMatcher matcher = new(StackedDictionarySnapshot.Build(stack));
        CascadeApplySummary summary = matcher.ApplyCascadeToBranch(proj, "v1", DictionaryRigorConfig.Balanced);

        Assert.Equal(1, summary.AutoFilledCount);
        Assert.Equal(1, summary.N1Count);
        Assert.Equal(1, summary.SkippedProtectedCount);

        UnitPageResult after = proj.QueryUnitsPage(new UnitQueryFilter("v1", 0, 50));
        Assert.Equal("Espada de hierro", after.Rows.First(r => r.Edid == "IronSword").TargetText);
        Assert.Equal(HitlState.MtSuggested, after.Rows.First(r => r.Edid == "IronSword").HitlState);
        Assert.Equal("Mi Espada Aprobada", after.Rows.First(r => r.Edid == "ProtectedSword").TargetText);
        Assert.Equal(HitlState.Approved, after.Rows.First(r => r.Edid == "ProtectedSword").HitlState);
        Assert.Equal(string.Empty, after.Rows.First(r => r.Edid == "Greet01").TargetText); // N5 never auto-filled!

        // Verify MCP tools expose active dictionaries and enrich get_batch_for_translation with N5 canonical terms
        LocProjMcpServer mcp = new(proj, activeDictionaries: stack);
        using JsonDocument listDoc = JsonDocument.Parse(mcp.ExecuteToolDirectJson("dictionary_list_active", JsonDocument.Parse("{}").RootElement));
        Assert.Equal(1, listDoc.RootElement.GetProperty("count").GetInt32());

        using JsonDocument batchDoc = JsonDocument.Parse(mcp.ExecuteToolDirectJson("get_batch_for_translation", JsonDocument.Parse("{\"branchSlug\":\"v1\"}").RootElement));
        string batchJson = batchDoc.RootElement.GetRawText();
        Assert.Contains("Carrera Blanca", batchJson);
    }

    [Fact]
    public void InMemoryBatchSnapshot_PenalizesAmbiguousEntropyAndEvaluates10kRowsSubSecond()
    {
        string dictPath = Path.Combine(_tempDir, "perf.locdict");
        using (LocDictStore store = LocDictStore.OpenOrCreate(dictPath, "perf-dict", "Perf Dict", tierKind: DictionaryTierKind.OfficialBase))
        {
            List<DictionaryEntryInput> seed =
            [
                new("Skyrim.esm:001000", "MISC", "FULL", SemanticDomain.Items, "Unambiguous Gem", "Gema inequívoca"),
                new("Skyrim.esm:002000", "MISC", "FULL", SemanticDomain.Items, "Ambiguous Token", "Ficha ambigua A"),
                new("Skyrim.esm:002001", "MISC", "FULL", SemanticDomain.Items, "Ambiguous Token", "Ficha ambigua B")
            ];
            for (int i = 0; i < 500; i++)
                seed.Add(new($"Skyrim.esm:{0x10000 + i:X6}", "WEAP", "FULL", SemanticDomain.Items, $"Nordic Blade {i}", $"Hoja nórdica {i}"));
            store.IngestEntries("Skyrim.esm", DictionarySourceKind.BaseGameBsa, "sha", seed);
        }

        StackedDictionarySnapshot snap = StackedDictionarySnapshot.Build([new ActiveDictionaryRef("perf-dict", dictPath, true, 1)]);
        StackedDictionaryMatcher matcher = new(snap);

        CascadeMatchResult clear = matcher.EvaluateUnit(1, "", "MISC", "FULL", "Unambiguous Gem", DictionaryRigorConfig.Balanced);
        CascadeMatchResult ambig = matcher.EvaluateUnit(2, "", "MISC", "FULL", "Ambiguous Token", DictionaryRigorConfig.Balanced);
        Assert.Equal(0.0, clear.ShannonEntropy);
        Assert.True(ambig.ShannonEntropy > 0.9);
        Assert.True(ambig.ConfidencePct < clear.ConfidencePct);

        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        int matched = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var r = matcher.EvaluateUnit(i, "", "WEAP", "FULL", $"Nordic Blade {i % 500}", DictionaryRigorConfig.Balanced);
            if (r.Level == CascadeMatchLevel.N2ExactDomain) matched++;
        }

        sw.Stop();
        Assert.Equal(10_000, matched);
        Assert.True(sw.ElapsedMilliseconds < 1500, $"Expected sub-second in-memory 10k evaluation, took {sw.ElapsedMilliseconds}ms");
    }
}
