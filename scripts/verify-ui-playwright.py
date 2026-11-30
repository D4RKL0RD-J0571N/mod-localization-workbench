"""Automated Playwright (Edge/Chromium) UX, layout, settings, i18n, and first-run guide verification suite.

Usage:
    python scripts/verify-ui-playwright.py --url http://localhost:5179 [--screenshots-dir path/to/out]
"""
import argparse
import json
from pathlib import Path
from playwright.sync_api import sync_playwright

MOCK_BRIDGE_JS = r"""
(() => {
  let hasProject = window.__TEST_INITIAL_MODE === 'loaded';
  let userSettings = {
    uiLanguage: window.__TEST_UI_LANG || 'en',
    theme: 'dark',
    accentColor: '#3b82f6',
    uiFontFamily: 'system',
    monoFontFamily: 'cascadia',
    uiFontSizePx: 13,
    editorFontSizePx: 13,
    gridRowHeightPx: 32,
    defaultSourceLocale: 'en',
    defaultTargetLocale: 'es',
    defaultPageSize: 200,
    defaultAutoPropagate: false,
    defaultShowQuickFilters: false,
    showTutorialOnStartup: window.__TEST_SHOW_TUTORIAL === true
  };
  window.__SAVED_SETTINGS = { ...userSettings };
  window.__EXPORTED_TEMPLATE = false;
  window.__SAVED_SESSION = null;
  window.__CASCADE_APPLIED = false;
  window.__REREAD_ADOPTED = false;
  window.__MATRIX_PREVIEWED = false;

  const mockDictionaries = [
    {
      metadata: {
        dictId: 'skyrimse-en-es-base',
        displayName: 'Skyrim SE Base (EN → ES)',
        gameId: 'skyrimse',
        sourceLocale: 'en',
        targetLocale: 'es',
        tierKind: 'officialBase',
        version: '1.0.0',
        author: 'Base Game Harvester',
        description: 'Official Skyrim SE + DLC strings',
        entryCount: 142850,
        termStatCount: 18420,
        filePath: 'dictionaries/skyrimse-en-es-base.locdict',
        updatedAtUtc: '2026-11-29T16:00:00Z'
      },
      enabled: true,
      priority: 1
    }
  ];
  let mockRigor = { preset: 'balanced', minAutoFillConfidence: 80, allowN4AutoFill: true, injectN5IntoLlm: true };

  const listeners = new Set();
  const sampleRows = [
    {
      unitId: 101, stableUnitKey: 'SampleMod.esp:000D62|INFO|NAM1|0', formKey: 'SampleMod.esp:000D62',
      recordSig: 'INFO', edid: 'SM_IntroGreet01', subrecordSig: 'NAM1', subrecordIndex: 0,
      stringTableKind: 'none', pexSafetyTier: 'na',
      sourceText: 'Follow me, <Alias=Player>. The mountain pass is not safe after dusk.',
      targetText: '', rereadingText: '', hitlState: 'untranslated', diffStatus: 'base', previousSourceText: null,
      qaSeverity: 'ok', qaReportJson: '[]', fuzDurationMs: 4200, reviewerComment: '', containerPath: 'SampleMod.esp', updatedAtUtc: ''
    },
    {
      unitId: 102, stableUnitKey: 'SampleMod.esp:000D65|BOOK|DESC|0', formKey: 'SampleMod.esp:000D65',
      recordSig: 'BOOK', edid: 'SM_Journal_01', subrecordSig: 'DESC', subrecordIndex: 0,
      stringTableKind: 'none', pexSafetyTier: 'na',
      sourceText: '<p align="center"><font face="$HandwrittenFont" size="24">Mountain Journal</font></p><img src="img://Textures/Interface/Books/Illuminated_Letters/D_letter.png" width="64" height="64"><font face="$HandwrittenFont">ay 4: Camped near <Global=GameDay> Watch.</font>[pagebreak]<font face="$HandwrittenFont">Day 5: Reached the high summit pass before dawn.</font>',
      targetText: 'Día 4: Acampamos cerca de la atalaya.', hitlState: 'needsReview', diffStatus: 'sourceModified',
      previousSourceText: '<font face="$HandwrittenFont">Day 3: Camped near Watch.</font>',
      qaSeverity: 'error', qaReportJson: JSON.stringify([
        { ruleCode: 'QA_TAG_PARITY', severity: 'ERROR', message: 'Missing required engine token: <Global=GameDay>' }
      ]), fuzDurationMs: null, reviewerComment: 'Check font tag', containerPath: 'SampleMod.esp', updatedAtUtc: ''
    },
    {
      unitId: 103, stableUnitKey: 'SampleMod.esp:001204|SPEL|FULL|0', formKey: 'SampleMod.esp:001204',
      recordSig: 'SPEL', edid: 'SM_WardAura', subrecordSig: 'FULL', subrecordIndex: 0,
      stringTableKind: 'none', pexSafetyTier: 'na',
      sourceText: 'Sanctuary Ward (+<25%> Armor)',
      targetText: 'Custodia del santuario (+<25%> Armadura)', hitlState: 'approved', diffStatus: 'unchanged',
      previousSourceText: null, qaSeverity: 'ok', qaReportJson: '[]', fuzDurationMs: null, reviewerComment: '', containerPath: 'SampleMod.esp', updatedAtUtc: ''
    },
    {
      unitId: 104, stableUnitKey: 'PEX|SM_MCM.pex|14', formKey: 'PEX:SM_MCM.pex',
      recordSig: 'PEX_', edid: 'SM_MCM.psc', subrecordSig: 'STR', subrecordIndex: 14,
      stringTableKind: 'pex', pexSafetyTier: 'tier1UiSafe',
      sourceText: 'Enable Follower Commentary ({0}%)',
      targetText: '', hitlState: 'mtSuggested', diffStatus: 'added', previousSourceText: null,
      qaSeverity: 'warn', qaReportJson: JSON.stringify([
        { ruleCode: 'QA_SUBTITLE_CPS', severity: 'WARN', message: 'Text length exceeds recommended UI width.' }
      ]), fuzDurationMs: null, reviewerComment: '', containerPath: 'scripts\\SM_MCM.pex', updatedAtUtc: ''
    },
    {
      unitId: 105, stableUnitKey: 'PEX|SM_MCM.pex|41', formKey: 'PEX:SM_MCM.pex',
      recordSig: 'PEX_', edid: 'SM_MCM.psc', subrecordSig: 'STR', subrecordIndex: 41,
      stringTableKind: 'pex', pexSafetyTier: 'tier3StructuralLocked',
      sourceText: 'OnConfigInit', targetText: 'OnConfigInit', hitlState: 'locked', diffStatus: 'unchanged',
      previousSourceText: null, qaSeverity: 'ok', qaReportJson: '[]', fuzDurationMs: null, reviewerComment: '', containerPath: 'scripts\\SM_MCM.pex', updatedAtUtc: ''
    }
  ];

  let assets = [
    { assetTaskId: 1, relativeAssetPath: 'textures\\sample\\notice_01.dds', assetKind: 'DDS_TEXTURE', sourceSha256: 'abc', transcribedSourceText: 'REWARD: 500 Gold', approvedTargetText: 'RECOMPENSA: 500 de oro', qaStatus: 'TEXT_APPROVED', fomodGroupKey: 'Posters', notes: 'Serif wood sign' }
  ];

  const recentProjects = [
    { path: 'workspace/sample-quest.locproj', name: 'Sample Quest Mod', sourceLocale: 'en', targetLocale: 'es', lastOpenedUtc: '2026-11-29T12:00:00Z' }
  ];

  const sampleProject = {
    projectId: 'sample-quest-es', name: 'Sample Quest Mod — Spanish', gameId: 'skyrimse',
    sourceLocale: 'en', targetLocale: 'es',
    branches: [
      { branchId: 1, branchSlug: 'v2.0', displayName: 'v2.0', upstreamVersion: '2.0', isPrimary: true, totalUnits: 5, translatedUnits: 3, approvedUnits: 2, containers: ['SampleMod.esp', 'scripts\\SM_MCM.pex'] },
      { branchId: 2, branchSlug: 'v1.5', displayName: 'v1.5', upstreamVersion: '1.5', isPrimary: false, totalUnits: 4, translatedUnits: 2, approvedUnits: 1, containers: ['SampleMod.esp'] }
    ]
  };

  function respond(id, result, error) {
    const payload = error ? { jsonrpc: '2.0', id, error: { code: -32000, message: error } } : { jsonrpc: '2.0', id, result };
    setTimeout(() => listeners.forEach((fn) => fn({ data: payload })), 8);
  }

  window.__emitHostDrop = (paths) => {
    listeners.forEach((fn) => fn({ data: { jsonrpc: '2.0', method: 'host.filesDropped', params: { paths } } }));
  };

  window.chrome = {
    webview: {
      addEventListener: (type, fn) => { if (type === 'message') listeners.add(fn); },
      postMessage: (msg) => {
        const { id, method, params } = msg;
        if (method === 'app.getInitialState') {
          if (!hasProject) return respond(id, { hasProject: false, recentProjects, settings: userSettings, externalLocales: [], localesDir: 'locales' });
          return respond(id, { hasProject: true, databasePath: 'workspace/sample-quest.locproj', project: sampleProject, glossary: [], recentProjects, settings: userSettings, externalLocales: [], localesDir: 'locales' });
        }
        if (method === 'settings.get') return respond(id, userSettings);
        if (method === 'settings.save') {
          userSettings = { ...userSettings, ...(params || {}) };
          window.__SAVED_SETTINGS = { ...userSettings };
          return respond(id, userSettings);
        }
        if (method === 'settings.reset') {
          userSettings = {
            uiLanguage: 'en', theme: 'dark', accentColor: '#3b82f6', uiFontFamily: 'system', monoFontFamily: 'cascadia',
            uiFontSizePx: 13, editorFontSizePx: 13, gridRowHeightPx: 32, defaultSourceLocale: 'en', defaultTargetLocale: 'es',
            defaultPageSize: 200, defaultAutoPropagate: false, defaultShowQuickFilters: false, showTutorialOnStartup: true
          };
          window.__SAVED_SETTINGS = { ...userSettings };
          return respond(id, userSettings);
        }
        if (method === 'i18n.listExternalLocales') return respond(id, { localesDir: 'locales', locales: [] });
        if (method === 'i18n.exportTemplate') {
          window.__EXPORTED_TEMPLATE = true;
          return respond(id, { path: 'locales/en.template.json', localesDir: 'locales' });
        }
        if (method === 'i18n.importLocaleFile') return respond(id, { cancelled: true });
        if (method === 'session.getState') return respond(id, { session: { schemaVersion: 1, layoutVersion: 1 }, activeProjectSession: null });
        if (method === 'session.saveProjectState') {
          window.__SAVED_SESSION = params;
          return respond(id, { saved: true, layoutVersion: 1 });
        }
        if (method === 'session.resetProjectLayout') return respond(id, { reset: true });
        if (method === 'dictionary.list') return respond(id, { dictionariesDir: 'dictionaries', dictionaries: mockDictionaries, rigor: mockRigor });
        if (method === 'dictionary.updateStack') {
          if (params?.rigor) mockRigor = params.rigor;
          return respond(id, { dictionariesDir: 'dictionaries', dictionaries: mockDictionaries, rigor: mockRigor });
        }
        if (method === 'dictionary.search') {
          return respond(id, {
            entries: [
              { formKey: 'Skyrim.esm:012EB7', recordSig: 'WEAP', subrecordSig: 'FULL', semanticDomain: 'ITEMS', sourceText: 'Iron Sword', targetText: 'Espada de hierro', qualityWeight: 1.0 },
              { formKey: 'Skyrim.esm:01397E', recordSig: 'LCTN', subrecordSig: 'FULL', semanticDomain: 'PLACES', sourceText: 'Whiterun', targetText: 'Carrera Blanca', qualityWeight: 1.0 }
            ]
          });
        }
        if (method === 'dictionary.evaluateUnit') {
          return respond(id, {
            loadedDictionaries: 1,
            match: {
              unitId: params?.unitId || 101,
              level: 'n5SubSegment',
              proposedTargetText: null,
              confidencePct: 71.5,
              stabilityRatio: 0.96,
              shannonEntropy: 0.12,
              eligibleForAutoFill: false,
              blockedReason: 'N5_HINT_ONLY_GRAMMAR_GUARD',
              sourceDictId: 'skyrimse-en-es-base',
              domain: 'dialogueQuests',
              subSegmentHints: [
                { sourceTerm: 'Whiterun', targetTerm: 'Carrera Blanca', domain: 'places', ngramLength: 1, confidencePct: 99, stabilityRatio: 1.0, shannonEntropy: 0.0, supportCount: 42, sourceDictId: 'skyrimse-en-es-base' },
                { sourceTerm: 'Mountain Pass', targetTerm: 'Paso de la montaña', domain: 'places', ngramLength: 2, confidencePct: 86, stabilityRatio: 0.85, shannonEntropy: 0.48, supportCount: 7, sourceDictId: 'skyrimse-en-es-base' }
              ]
            }
          });
        }
        if (method === 'dictionary.applyCascade') {
          window.__CASCADE_APPLIED = true;
          return respond(id, {
            dryRun: Boolean(params?.dryRun),
            summary: { evaluatedUnits: 5, autoFilledCount: 2, n1Count: 1, n2Count: 1, n3Count: 0, n4Count: 0, n4DegradedAmbiguousCount: 1, n5HintedUnitsCount: 2, skippedProtectedCount: 2, elapsedMilliseconds: 4 },
            project: sampleProject
          });
        }
        if (method === 'project.pickFile') {
          return respond(id, { cancelled: false, path: 'mods/SampleMod.esp', fileName: 'SampleMod.esp', suggestedLocProjPath: 'workspace/SampleMod.locproj' });
        }
        if (method === 'project.suggestLocProjPath') return respond(id, { suggestedLocProjPath: 'workspace/SampleMod.locproj' });
        if (method === 'project.quickStartFromPlugin') {
          hasProject = true;
          return respond(id, {
            state: { hasProject: true, databasePath: 'workspace/SampleMod.locproj', project: { ...sampleProject, name: params.projectName || 'SampleMod', sourceLocale: params.sourceLocale, targetLocale: params.targetLocale }, glossary: [], recentProjects, settings: userSettings },
            added: 5, hydrated: 0, checkedCount: 5, errors: 1, warnings: 1
          });
        }
        if (method === 'project.openPath') {
          hasProject = true;
          return respond(id, { hasProject: true, databasePath: params.path, project: sampleProject, glossary: [], recentProjects, settings: userSettings });
        }
        if (method === 'system.pickFolder') return respond(id, { cancelled: false, path: 'workspace/custom-export' });
        if (method === 'system.openFolder') return respond(id, { opened: true });
        if (!hasProject && !['ai.detectConnections', 'ai.getMcpServerSnippet', 'project.pickAndOpen', 'project.createAndOpen'].includes(method)) {
          return respond(id, null, 'No .locproj project is currently open.');
        }
        if (method === 'units.queryPage') {
          const q = (params?.searchQuery || '').toLowerCase();
          let rows = q ? sampleRows.filter((r) => r.sourceText.toLowerCase().includes(q) || r.targetText.toLowerCase().includes(q)) : sampleRows;
          if (params?.onlyQueuedForMcp) rows = rows.filter((r) => r.queuedForMcp);
          return respond(id, {
            totalMatched: rows.length, rows,
            stateCounts: { UNTRANSLATED: 1, MT_SUGGESTED: 1, NEEDS_REVIEW: 1, APPROVED: 1, LOCKED: 1 },
            diffCounts: { BASE: 1, SOURCE_MODIFIED: 1, ADDED: 1, UNCHANGED: 2 },
            qaCounts: { OK: 3, WARN: 1, ERROR: 1 },
            recordCounts: { INFO: 1, BOOK: 1, SPEL: 1, PEX_: 2 },
            queuedMcpCount: sampleRows.filter((r) => r.queuedForMcp).length
          });
        }
        if (method === 'units.getContextInspector') {
          const u = sampleRows.find((r) => r.unitId === params.unitId) || sampleRows[0];
          return respond(id, {
            unit: u,
            speaker: u.recordSig === 'INFO' ? { formKey: 'SampleMod.esp:000A10', edid: 'SM_Elara', displayName: 'Elara', gender: 'Female', race: 'Nord', voiceType: 'FemaleYoungEager' } : null,
            quest: u.recordSig === 'INFO' ? { formKey: 'SampleMod.esp:000A01', edid: 'SM_MainQuest', displayName: 'Mountain Crossing' } : null,
            topicTitle: u.recordSig === 'INFO' ? 'Let us move.' : null,
            callSiteNote: u.recordSig === 'PEX_' ? 'AddToggleOptionST(0)' : null,
            dialogueThread: [], tmMatches: [], glossaryHits: [], aiCandidates: [], revisions: []
          });
        }
        if (method === 'ai.detectConnections') {
          return respond(id, [{ id: 'ollama', label: 'Ollama CLI', providerKind: 'cliAgent', endpointOrCommand: 'ollama', argsTemplate: 'run {model}', isOnline: true, hasEnvApiKey: false, latencyMs: 10, availableModels: ['qwen2.5:14b'], notes: 'Ready' }]);
        }
        if (method === 'ai.getMcpServerSnippet') return respond(id, { databasePath: 'workspace/sample-quest.locproj', configJson: '{}' });
        if (method === 'assets.list') return respond(id, assets);
        if (method === 'assets.create') {
          assets = [...assets, { assetTaskId: assets.length + 1, relativeAssetPath: params.relativeAssetPath, assetKind: 'DDS_TEXTURE', sourceSha256: '', transcribedSourceText: params.transcribedSourceText, approvedTargetText: params.approvedTargetText, qaStatus: 'PENDING_TRANSCRIPTION', fomodGroupKey: 'Posters', notes: params.notes }];
          return respond(id, assets);
        }
        if (method === 'export.buildPackage') return respond(id, { outputDir: params.outputDir || 'release-build', exportedCount: 3, pexPatchedCount: 1, wroteFomod: true });
        if (method === 'qa.runBranchCheck') return respond(id, { checkedCount: 5, errors: 1, warnings: 1 });
        if (method === 'consistency.audit') {
          return respond(id, {
            branchSlug: params.branchSlug || 'v2.0',
            totalEvaluatedUnits: 5,
            formKeyConflictCount: 0,
            sourceTextConflictCount: 1,
            officialDivergenceCount: 0,
            conflicts: [{
              conflictKey: 'TEXT|iron sword',
              kind: 'sourceTextDivergence',
              domain: 'items',
              formKey: 'SampleMod.esp:000D62',
              sourceText: 'Iron Sword',
              allUnitIds: [101, 102],
              variants: [
                { targetText: 'Espada de hierro', occurrenceCount: 2, containers: ['SampleMod.esp'], unitIds: [101], isOfficialBase: true },
                { targetText: 'Sable de hierro', occurrenceCount: 1, containers: ['scripts\\SM_MCM.pex'], unitIds: [102], isOfficialBase: false }
              ]
            }]
          });
        }
        if (method === 'consistency.unify') return respond(id, { updatedCount: 1, skippedLockedCount: 0 });
        if (method === 'matrix.listPresets') {
          return respond(id, {
            presets: [{
              presetId: 'typography-cleanup',
              displayName: 'Typography & Spacing Cleanup',
              description: 'Starter rules preset',
              author: 'Built-in',
              rules: [{ name: 'Collapse spaces', enabled: true, pattern: '  +', replacement: ' ', isRegex: true, caseSensitive: false, domainFilter: 'ALL' }]
            }]
          });
        }
        if (method === 'matrix.apply') {
          window.__MATRIX_PREVIEWED = true;
          return respond(id, {
            result: {
              presetId: 'typography-cleanup',
              dryRun: Boolean(params?.dryRun),
              evaluatedCount: 5,
              modifiedCount: 1,
              skippedProtectedCount: 1,
              previews: [{ unitId: 102, stableUnitKey: 'SampleMod.esp:000D65|BOOK|DESC|0', beforeText: 'Día 4:  Acampamos', afterText: 'Día 4: Acampamos' }]
            }
          });
        }
        if (method === 'bsa.pickAndList' || method === 'bsa.listEntries') {
          return respond(id, {
            cancelled: false,
            archivePath: 'mods/SampleMod.bsa',
            archiveName: 'SampleMod.bsa',
            entries: [
              { virtualPath: 'scripts\\SM_MCM.pex', extension: '.pex', importable: true },
              { virtualPath: 'interface\\translations\\SampleMod_english.txt', extension: '.txt', importable: true }
            ]
          });
        }
        if (method === 'rereading.loadFile') {
          sampleRows[0].rereadingText = 'Sígueme, <Alias=Player>. El paso de montaña es peligroso al anochecer.';
          return respond(id, { cancelled: false, fileName: 'PreviousTranslation.esp', matchedUnits: 1 });
        }
        if (method === 'rereading.adopt') {
          sampleRows[0].targetText = sampleRows[0].rereadingText;
          window.__REREAD_ADOPTED = true;
          return respond(id, { adopted: true });
        }
        if (method === 'rereading.clear') {
          sampleRows.forEach((r) => { r.rereadingText = ''; });
          return respond(id, { cleared: true });
        }
        if (method === 'audio.resolveUnitVoice') {
          const silentWavB64 = 'UklGRjQAAABXQVZFZm10IBAAAAABAAEAESsAACJWAAACABAAZGF0YRAAAAAAAAAAAAAAAAAAAAAAAAAA';
          return respond(id, {
            found: true,
            playable: true,
            sourceKind: 'bsa',
            virtualPath: 'sound\\voice\\SampleMod.esp\\FemaleYoungEager\\SM_IntroGreet01_00000D62_1.fuz',
            archiveName: 'SampleMod.bsa',
            originalFormat: 'FUZ',
            hasLipSync: true,
            durationMs: 4200,
            sampleRate: 22050,
            channels: 1,
            decoderBackend: 'Windows-MediaFoundation',
            waveformPeaks: Array.from({ length: 36 }, (_, i) => Number((0.2 + 0.75 * Math.abs(Math.sin(i * 0.45))).toFixed(2))),
            audioDataUrl: `data:audio/wav;base64,${silentWavB64}`
          });
        }
        if (method === 'audio.pickVoiceRoot') {
          return respond(id, { cancelled: false, addedRoot: 'Skyrim/Data', voiceSearchRoots: ['Skyrim/Data'] });
        }
        if (method === 'units.setMcpQueue') {
          const ids = params?.unitIds || [];
          const q = params?.queued !== false;
          sampleRows.forEach((r) => { if (ids.includes(r.unitId)) r.queuedForMcp = q; });
          const totalQueuedInBranch = sampleRows.filter((r) => r.queuedForMcp).length;
          return respond(id, { branchSlug: params?.branchSlug || 'v2.0', updatedCount: ids.length, totalQueuedInBranch });
        }
        if (method === 'units.clearMcpQueue') {
          sampleRows.forEach((r) => { r.queuedForMcp = false; });
          return respond(id, { branchSlug: params?.branchSlug || 'v2.0', clearedCount: 1, totalQueuedInBranch: 0 });
        }
        return respond(id, { ok: true });
      }
    }
  };
})();
"""


def assert_layout_clean(page, label: str, max_toolbar_h: int) -> None:
    """Asserts zero horizontal body overflow and zero grid-header bleed into the right inspector."""
    metrics = page.evaluate("""() => {
      const vw = window.innerWidth;
      const bodyOverflowX = document.documentElement.scrollWidth > vw + 1;
      const toolbar = document.querySelector('.grid-toolbar');
      const toolbarH = toolbar ? Math.round(toolbar.getBoundingClientRect().height) : 0;
      const center = document.querySelector('.center-pane');
      const header = document.querySelector('.grid-header');
      const scrollViewport = document.querySelector('.grid-scroll-viewport');
      const rightPane = document.querySelector('.right-inspector');
      let headerBleedsIntoRight = false;
      if (center && scrollViewport && rightPane) {
        const cRect = center.getBoundingClientRect();
        const rRect = rightPane.getBoundingClientRect();
        headerBleedsIntoRight = cRect.right > rRect.left + 1;
      }
      const headerCellBleed = header && center ? Array.from(header.children).some((el) => {
        const rect = el.getBoundingClientRect();
        const cRect = center.getBoundingClientRect();
        const style = window.getComputedStyle(scrollViewport);
        return (style.overflowX === 'visible') && rect.right > cRect.right + 1;
      }) : false;
      const leftTop = document.querySelector('.top-group-left');
      const allTopGroups = document.querySelectorAll('.top-strip > .top-group');
      let topBarCollision = false;
      if (leftTop && allTopGroups.length >= 2) {
        const lRect = leftTop.getBoundingClientRect();
        const rRect = allTopGroups[1].getBoundingClientRect();
        topBarCollision = lRect.right > rRect.left + 1;
      }
      return { vw, bodyOverflowX, toolbarH, headerBleedsIntoRight, headerCellBleed, topBarCollision };
    }""")
    print(f"[{label}] {json.dumps(metrics)}")
    assert not metrics["bodyOverflowX"], f"{label}: body horizontal overflow detected"
    assert not metrics["headerBleedsIntoRight"], f"{label}: center pane overflows into right inspector"
    assert not metrics["headerCellBleed"], f"{label}: grid header cells bleed outside scroll container"
    assert not metrics["topBarCollision"], f"{label}: top bar left group overlaps right group"
    assert metrics["toolbarH"] <= max_toolbar_h, f"{label}: toolbar wrapped too tall ({metrics['toolbarH']}px > {max_toolbar_h}px)"


def save_shot(page, out_dir: Path | None, name: str) -> None:
    if out_dir is not None:
        page.screenshot(path=str(out_dir / name))


def run_suite(url: str, shots_dir: Path | None) -> None:
    page_errors: list[tuple[str, str]] = []
    console_errors: list[tuple[str, str]] = []

    with sync_playwright() as p:
        browser = p.chromium.launch(headless=True, channel="msedge")

        # 1. First-Run Guide & Tips (showTutorialOnStartup=true) -> Toggle False -> Welcome Hub -> Drag & Drop
        ctx = browser.new_context(viewport={"width": 1560, "height": 940})
        ctx.add_init_script("window.__TEST_INITIAL_MODE = 'empty'; window.__TEST_SHOW_TUTORIAL = true;" + MOCK_BRIDGE_JS)
        page = ctx.new_page()
        page.on("pageerror", lambda e: page_errors.append(("first-run", str(e))))
        page.on("console", lambda m: console_errors.append(("first-run", m.text)) if m.type == "error" and "404" not in m.text else None)
        page.goto(url)
        page.wait_for_load_state("networkidle")
        page.wait_for_timeout(250)

        assert page.get_by_text("Quick-Start Guide & Pro Tips").is_visible()
        assert page.locator(".guide-card").count() == 6
        startup_toggle = page.locator(".guide-startup-toggle input[type='checkbox']")
        assert startup_toggle.is_checked()
        save_shot(page, shots_dir, "after_i18n_01_guide_en_1560.png")

        # Disable show-on-startup boolean and verify persistence RPC fired
        startup_toggle.uncheck()
        page.wait_for_timeout(150)
        assert page.evaluate("window.__SAVED_SETTINGS.showTutorialOnStartup") is False

        # Transition to Welcome Hub
        page.get_by_role("button", name="Start Translating →").click()
        page.wait_for_timeout(150)
        assert page.get_by_text("Start translating a mod plugin").is_visible()
        assert page.get_by_role("button", name="Export").count() == 0
        save_shot(page, shots_dir, "after_01_welcome_hub_1560.png")

        # Simulate drag-and-drop of a Bethesda plugin onto the empty window
        page.evaluate("window.__emitHostDrop(['mods/SampleMod.esp'])")
        page.wait_for_timeout(200)
        assert page.get_by_text("Start Translating a Plugin").is_visible()
        save_shot(page, shots_dir, "after_02_quick_plugin_setup.png")

        # Complete quick setup and verify live grid loads with toast
        page.get_by_role("button", name="Open & Start Translating").click()
        page.wait_for_timeout(350)
        assert page.locator(".grid-row").count() == 5
        assert page.locator(".toast-card").is_visible()
        ctx.close()

        # 2. Loaded Workspace at 1560x940 and 1180x720 + Settings, Spanish i18n, Themes, Density & Modals
        for vw, vh, tag, max_tb in [(1560, 940, "1560", 48), (1180, 720, "1180", 76)]:
            ctx = browser.new_context(viewport={"width": vw, "height": vh})
            ctx.add_init_script("window.__TEST_INITIAL_MODE = 'loaded'; window.__TEST_SHOW_TUTORIAL = false;" + MOCK_BRIDGE_JS)
            page = ctx.new_page()
            page.on("pageerror", lambda e: page_errors.append((tag, str(e))))
            page.on("console", lambda m: console_errors.append((tag, m.text)) if m.type == "error" and "404" not in m.text else None)
            page.goto(url)
            page.wait_for_load_state("networkidle")
            page.wait_for_timeout(300)
            page.locator(".grid-row").first.click()
            page.wait_for_timeout(250)

            assert_layout_clean(page, f"loaded-dark-{tag}", max_tb)
            save_shot(page, shots_dir, f"after_03_loaded_dark_{tag}.png")

            if tag == "1560":
                # Phase 4B: Dialogue Voice Audio Player on INFO row 1 (SM_IntroGreet01)
                assert page.locator("[data-testid='dialogue-audio-player']").is_visible()
                assert page.locator("[data-testid='dialogue-audio-player'] .voice-bar").count() == 36
                assert page.locator("[data-testid='dialogue-audio-player']").get_by_text("FUZ", exact=True).is_visible()
                assert page.locator("[data-testid='dialogue-audio-player']").get_by_text("LIP", exact=True).is_visible()
                page.locator("[data-testid='dialogue-audio-player']").get_by_role("button", name="1x").click()
                page.wait_for_timeout(80)
                assert page.locator("[data-testid='dialogue-audio-player']").get_by_role("button", name="1.25x").is_visible()
                save_shot(page, shots_dir, "after_v3_01_dialogue_audio_1560.png")

                # Phase 4B: Rich Skyrim Book Preview on BOOK:DESC row 2 (SM_Journal_01)
                page.locator(".grid-row").nth(1).click()
                page.wait_for_timeout(200)
                page.locator(".editor-dock").get_by_role("button", name="Book", exact=True).click()
                page.wait_for_timeout(200)
                assert page.locator("[data-testid='book-preview-panel']").is_visible()
                assert page.locator(".book-dropcap", has_text="D").is_visible()
                assert page.locator("[data-testid='book-parity-warning']").is_visible()
                save_shot(page, shots_dir, "after_v3_02_book_preview_1560.png")
                page.locator("[data-testid='book-preview-panel']").get_by_role("button", name="Next").click()
                page.wait_for_timeout(120)
                assert page.locator("[data-testid='book-preview-panel']").get_by_text("Day 5: Reached the high summit pass").is_visible()

                # Return to row 1 for remaining Phase 1/2 checks
                page.locator(".grid-row").first.click()
                page.wait_for_timeout(200)
                page.locator(".dv-tab", has_text="Context & Audit").click()
                page.wait_for_timeout(120)

                # Inbound MCP Queue & AI Modal UX check
                page.locator("[data-testid='editor-queue-mcp-btn']").click()
                page.wait_for_timeout(180)
                assert page.locator(".pill-mcp-queue", has_text="MCP").first.is_visible()
                assert page.locator("[data-testid='filter-mcp-queue']").get_by_text("1", exact=True).is_visible()
                page.get_by_role("button", name="AI", exact=True).click()
                page.wait_for_timeout(150)
                page.get_by_role("button", name="Inbound MCP Server (Antigravity / Claude)").click()
                page.wait_for_timeout(150)
                assert page.locator("[data-testid='modal-mcp-queue-badge']").get_by_text("Queued for MCP: 1 unit(s)").is_visible()
                page.keyboard.press("Escape")
                page.wait_for_timeout(120)

                # Verify Dockview panels + N5 SubSegmentHintBar chips + Dictionaries dock tab + session persistence
                assert page.locator(".workbench-dockview").is_visible()
                assert page.locator("[data-testid='n5-hint-strip']").is_visible()
                assert page.locator(".n5-term-chip").count() == 2
                page.locator(".n5-term-chip").first.click()
                page.wait_for_timeout(120)
                assert "Carrera Blanca" in (page.locator(".cm-content").inner_text() or "")

                # Click Dictionaries dock tab, run Dry-Run cascade preview, and capture screenshot
                page.locator(".dv-tab", has_text="Dictionaries").click()
                page.wait_for_timeout(200)
                assert page.get_by_text("Skyrim SE Base (EN → ES)").is_visible()
                page.get_by_role("button", name="Preview (Dry-Run)").click()
                page.wait_for_timeout(200)
                assert page.evaluate("window.__CASCADE_APPLIED") is True
                save_shot(page, shots_dir, "after_v2_01_dockview_dictionaries_1560.png")

                # Phase 2: Multi-Mod tabs, Audit & Rules dock tab, Perspectives, BSA modal, Rereading reference
                assert page.locator("[data-testid='multimod-tab-strip']").is_visible()
                assert page.locator(".multimod-tab").count() == 3

                page.locator(".dv-tab", has_text="Audit & Rules").click()
                page.wait_for_timeout(150)
                page.get_by_role("button", name="Run Cross-Mod Audit").click()
                page.wait_for_timeout(200)
                assert page.get_by_text("Iron Sword").is_visible()
                page.get_by_role("button", name="Matrix (rules/)").click()
                page.wait_for_timeout(150)
                page.get_by_role("button", name="Preview Matrix").click()
                page.wait_for_timeout(200)
                assert page.evaluate("window.__MATRIX_PREVIEWED") is True
                save_shot(page, shots_dir, "after_v2_02_audit_matrix_1560.png")

                # Perspective switcher
                page.locator("select[aria-label='Workspace Perspective']").select_option("consistency-rules")
                page.wait_for_timeout(200)
                assert page.locator(".workbench-dock-container").get_attribute("data-perspective") == "consistency-rules"
                page.locator("select[aria-label='Workspace Perspective']").select_option("fast-translation")
                page.wait_for_timeout(200)

                # BSA Archive Browser modal
                page.locator("button[aria-label='BSA Archive Browser & Extractor']").click()
                page.wait_for_timeout(150)
                page.get_by_role("button", name="Open .BSA Archive").click()
                page.wait_for_timeout(200)
                assert page.locator(".modal-box").get_by_text("scripts\\SM_MCM.pex").is_visible()
                save_shot(page, shots_dir, "after_v2_03_bsa_browser_modal.png")
                page.keyboard.press("Escape")
                page.wait_for_timeout(150)

                # Side-by-Side Rereading reference + Adopt Reference
                page.get_by_role("button", name="Reread").click()
                page.wait_for_timeout(250)
                assert page.locator(".reread-banner").is_visible()
                page.get_by_role("button", name="Adopt Reference").click()
                page.wait_for_timeout(200)
                assert page.evaluate("window.__REREAD_ADOPTED") is True

                # Switch back to Context & Audit tab and test Reset Dock Layout + session persistence
                page.locator(".dv-tab", has_text="Context & Audit").click()
                page.wait_for_timeout(120)
                page.locator("button[aria-label='Reset Dock Layout']").click()
                page.wait_for_timeout(550)
                saved_sess = page.evaluate("window.__SAVED_SESSION")
                assert saved_sess is not None and saved_sess.get("projectId") == "sample-quest-es"
                assert saved_sess.get("projectSession", {}).get("layoutVersion") == 1

                # Open Settings -> Switch to Spanish -> Verify live translation across workbench & Dockview tabs
                page.locator("button[aria-label='Settings']").click()
                page.wait_for_timeout(150)
                assert page.get_by_text("Workbench Settings & Personalization").is_visible()
                page.locator(".modal-box select").first.select_option("es")
                page.wait_for_timeout(150)
                assert page.get_by_text("Configuración y Personalización de la Aplicación").is_visible()
                assert page.get_by_role("button", name="Abrir Plugin").is_visible()
                save_shot(page, shots_dir, "after_i18n_02_settings_es.png")

                # Themes & Colors -> Parchment Sepia + Amber accent
                page.get_by_role("button", name="Temas y Colores").click()
                page.wait_for_timeout(100)
                page.get_by_role("button", name="Parchment Sepia").click()
                page.locator("button[aria-label='Accent #d97706']").click()
                page.wait_for_timeout(120)
                assert page.evaluate("document.documentElement.getAttribute('data-theme')") == "parchment"
                assert page.evaluate("window.__SAVED_SETTINGS.accentColor") == "#d97706"

                # Fonts & Grid -> Spacious (38px) row density
                page.get_by_role("button", name="Fuentes y Tabla").click()
                page.wait_for_timeout(100)
                page.get_by_role("button", name="Amplia (38px)").click()
                page.wait_for_timeout(120)
                assert page.evaluate("window.__SAVED_SETTINGS.gridRowHeightPx") == 38

                # Translate the App -> Export template
                page.get_by_role("button", name="Traducir la App").click()
                page.wait_for_timeout(100)
                page.get_by_role("button", name="Exportar en.template.json").click()
                page.wait_for_timeout(150)
                assert page.evaluate("window.__EXPORTED_TEMPLATE") is True
                save_shot(page, shots_dir, "after_i18n_03_translate_app_tab_es.png")

                # Close Settings and verify Spanish + Parchment + 38px grid stays overflow-free
                page.get_by_role("button", name="Listo").click()
                page.wait_for_timeout(200)
                assert_layout_clean(page, "loaded-parchment-es-1560", 48)
                save_shot(page, shots_dir, "after_i18n_04_loaded_parchment_es_1560.png")

                # Reset defaults back to English + Dark for remaining assertions
                page.locator("button[aria-label='Ajustes']").click()
                page.wait_for_timeout(100)
                page.get_by_role("button", name="Restablecer Valores").click()
                page.wait_for_timeout(150)
                page.get_by_role("button", name="Done").click()
                page.wait_for_timeout(150)

                # Paper theme toggle
                page.locator("button[aria-label='Switch Dark / Paper theme']").click()
                page.wait_for_timeout(150)
                save_shot(page, shots_dir, "after_04_loaded_paper_1560.png")
                page.locator("button[aria-label='Switch Dark / Paper theme']").click()

                # Zero search results empty state + Reset Filters
                page.locator("input[placeholder*='Search text']").fill("zzzz_no_match")
                page.wait_for_timeout(250)
                assert page.get_by_text("No strings match your active search or filters").is_visible()
                save_shot(page, shots_dir, "after_05_zero_results_empty_state.png")
                page.locator(".grid-empty-state button").click()
                page.wait_for_timeout(250)
                assert page.locator(".grid-row").count() == 5

                # Export modal + Build + Open Folder button + Escape close
                page.get_by_role("button", name="Export").click()
                page.wait_for_timeout(150)
                assert page.get_by_text("Export Format").is_visible()
                page.get_by_role("button", name="Build Package").click()
                page.wait_for_timeout(250)
                assert page.get_by_role("button", name="Open Output Folder").is_visible()
                save_shot(page, shots_dir, "after_06_export_modal_success.png")
                page.keyboard.press("Escape")
                page.wait_for_timeout(150)

                # Shortcuts modal via ? key
                page.locator(".top-strip").click(position={"x": 5, "y": 5})
                page.keyboard.press("?")
                page.wait_for_timeout(150)
                assert page.get_by_text("Keyboard Shortcuts").is_visible()
                save_shot(page, shots_dir, "after_07_shortcuts_modal.png")
                page.keyboard.press("Escape")

                # Assets view + add task
                page.get_by_role("button", name="Assets").click()
                page.wait_for_timeout(200)
                assert page.get_by_role("button", name="Add Texture Task").is_visible()
                save_shot(page, shots_dir, "after_08_assets_view.png")
            ctx.close()

        # 3. Compact 1180x720 in Spanish to guarantee zero overflow with longer localized labels
        ctx = browser.new_context(viewport={"width": 1180, "height": 720})
        ctx.add_init_script("window.__TEST_INITIAL_MODE = 'loaded'; window.__TEST_UI_LANG = 'es'; window.__TEST_SHOW_TUTORIAL = false;" + MOCK_BRIDGE_JS)
        page = ctx.new_page()
        page.on("pageerror", lambda e: page_errors.append(("es-1180", str(e))))
        page.on("console", lambda m: console_errors.append(("es-1180", m.text)) if m.type == "error" and "404" not in m.text else None)
        page.goto(url)
        page.wait_for_load_state("networkidle")
        page.wait_for_timeout(300)
        assert_layout_clean(page, "loaded-dark-es-1180", 76)
        save_shot(page, shots_dir, "after_i18n_05_loaded_es_1180.png")
        ctx.close()

        browser.close()

    assert len(page_errors) == 0, f"Unexpected page errors: {page_errors}"
    assert len(console_errors) == 0, f"Unexpected console errors: {console_errors}"
    print("PLAYWRIGHT_UX_SUITE_PASSED")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--url", default="http://localhost:5179")
    parser.add_argument("--screenshots-dir", default="")
    args = parser.parse_args()
    shots = Path(args.screenshots_dir) if args.screenshots_dir else None
    if shots:
        shots.mkdir(parents=True, exist_ok=True)
    run_suite(args.url, shots)


if __name__ == "__main__":
    main()
