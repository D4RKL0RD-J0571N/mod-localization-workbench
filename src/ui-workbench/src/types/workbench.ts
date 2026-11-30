export type HitlState =
  | 'untranslated'
  | 'mtSuggested'
  | 'needsReview'
  | 'humanEdited'
  | 'approved'
  | 'locked';

export type UpstreamDiffStatus = 'base' | 'unchanged' | 'sourceModified' | 'added' | 'removed';
export type QaSeverity = 'ok' | 'info' | 'warn' | 'error';
export type PexSafetyTier = 'na' | 'tier1UiSafe' | 'tier2ReviewGated' | 'tier3StructuralLocked';
export type SearchMode = 'smart' | 'substring' | 'exact' | 'regex' | 'fts5';
export type SearchScope = 'all' | 'source' | 'target' | 'identity' | 'notes';
export type TargetPresenceFilter = 'all' | 'empty' | 'translated' | 'identicalToSource' | 'hasPlaceholders' | 'hasPendingCandidates';
export type BatchScopeKind = 'selectedIds' | 'currentFilter';
export type ReplaceTargetField = 'targetText' | 'reviewerComment';
export type BulkTransitionAction =
  | 'approveQaClean'
  | 'markNeedsReview'
  | 'lock'
  | 'unlock'
  | 'resetUntranslated'
  | 'acceptCleanAiCandidates'
  | 'copySourceAndApprove';
export type SpreadsheetPasteMode = 'autoDetect' | 'keyedRows' | 'positionalTargets';

export interface BranchSummaryDto {
  branchId: number;
  branchSlug: string;
  displayName: string;
  upstreamVersion: string;
  isPrimary: boolean;
  totalUnits: number;
  translatedUnits: number;
  approvedUnits: number;
  containers: string[];
}

export interface ProjectSummaryDto {
  projectId: string;
  name: string;
  gameId: string;
  sourceLocale: string;
  targetLocale: string;
  branches: BranchSummaryDto[];
}

export interface GlossaryTermDto {
  termId: number;
  sourceTerm: string;
  targetTerm: string;
  matchMode: string;
  termKind: 'preferred' | 'doNotTranslate' | 'forbidden';
  genderHint: string;
  domainScope: string;
  notes: string;
}

export type AppThemeId = 'dark' | 'paper' | 'nordic' | 'obsidian' | 'parchment';
export type UiFontId = 'system' | 'inter' | 'serif' | 'readable';
export type MonoFontId = 'cascadia' | 'jetbrains' | 'consolas' | 'fira';

export interface AppUserSettings {
  uiLanguage: string;
  theme: AppThemeId;
  accentColor: string;
  uiFontFamily: UiFontId;
  monoFontFamily: MonoFontId;
  uiFontSizePx: number;
  editorFontSizePx: number;
  gridRowHeightPx: number;
  defaultSourceLocale: string;
  defaultTargetLocale: string;
  defaultPageSize: number;
  defaultAutoPropagate: boolean;
  defaultShowQuickFilters: boolean;
  showTutorialOnStartup: boolean;
}

export interface ExternalLocaleInfo {
  code: string;
  name: string;
  nativeName: string;
  author: string;
  keyCount: number;
  filePath: string;
}

export interface RecentProjectEntry {
  path: string;
  name: string;
  sourceLocale: string;
  targetLocale: string;
  lastOpenedUtc: string;
}

export interface InitialStateResult {
  hasProject: boolean;
  databasePath?: string;
  project?: ProjectSummaryDto;
  glossary?: GlossaryTermDto[];
  recentProjects?: RecentProjectEntry[];
  pendingPluginPath?: string | null;
  suggestedLocProjPath?: string | null;
  settings?: AppUserSettings;
  externalLocales?: ExternalLocaleInfo[];
  localesDir?: string;
  dictionariesDir?: string;
  workspaceSession?: ProjectWorkspaceSession | null;
}

export type SemanticDomain =
  | 'general'
  | 'items'
  | 'namesActors'
  | 'places'
  | 'magicPerks'
  | 'dialogueQuests'
  | 'uiScripts';

export type DictionaryTierKind = 'personal' | 'community' | 'officialBase' | 'workspaceHistory';

export interface DictionaryMetadataDto {
  dictId: string;
  displayName: string;
  gameId: string;
  sourceLocale: string;
  targetLocale: string;
  tierKind: DictionaryTierKind;
  version: string;
  author: string;
  description: string;
  entryCount: number;
  termStatCount: number;
  filePath: string;
  updatedAtUtc: string;
}

export interface RegisteredDictionaryItem {
  metadata: DictionaryMetadataDto;
  enabled: boolean;
  priority: number;
}

export interface ActiveDictionaryRef {
  dictId: string;
  filePath: string;
  enabled: boolean;
  priority: number;
  tierKind: DictionaryTierKind;
}

export interface DictionaryRigorConfig {
  preset: 'conservative' | 'balanced' | 'exploratory' | 'custom';
  minAutoFillConfidence: number;
  allowN4AutoFill: boolean;
  injectN5IntoLlm: boolean;
}

export interface DictionaryStateResponse {
  dictionariesDir: string;
  dictionaries: RegisteredDictionaryItem[];
  rigor: DictionaryRigorConfig;
}

export interface SubSegmentTermHint {
  sourceTerm: string;
  targetTerm: string;
  domain: SemanticDomain;
  ngramLength: number;
  confidencePct: number;
  stabilityRatio: number;
  shannonEntropy: number;
  supportCount: number;
  sourceDictId: string;
}

export type CascadeMatchLevel =
  | 'none'
  | 'n1ExactIdentity'
  | 'n2ExactDomain'
  | 'n3ExactGlobal'
  | 'n4Structural'
  | 'n5SubSegment'
  | 'n6LlmContextual';

export interface CascadeMatchResult {
  unitId: number;
  level: CascadeMatchLevel;
  proposedTargetText?: string | null;
  confidencePct: number;
  stabilityRatio: number;
  shannonEntropy: number;
  eligibleForAutoFill: boolean;
  blockedReason?: string | null;
  sourceDictId?: string | null;
  domain: SemanticDomain;
  subSegmentHints: SubSegmentTermHint[];
}

export interface CascadeApplySummary {
  evaluatedUnits: number;
  autoFilledCount: number;
  n1Count: number;
  n2Count: number;
  n3Count: number;
  n4Count: number;
  n4DegradedAmbiguousCount: number;
  n5HintedUnitsCount: number;
  skippedProtectedCount: number;
  elapsedMilliseconds: number;
}

export interface PortableDictionaryEntry {
  formKey: string;
  recordSig: string;
  subrecordSig: string;
  semanticDomain: string;
  sourceText: string;
  targetText: string;
  qualityWeight: number;
}

export interface WorkspaceTabState {
  tabId: string;
  branchSlug: string;
  containerFilter: string;
  searchQuery: string;
  searchMode: SearchMode;
  searchScope: SearchScope;
  hitlState: HitlState | 'all';
  sortField: string;
  sortDirection: 'ASC' | 'DESC';
  pageOffset: number;
  selectedUnitId?: number | null;
  scrollTopPx?: number;
  checkedUnitIds?: number[];
}

export interface ProjectWorkspaceSession {
  lastKnownPath: string;
  layoutVersion: number;
  activePerspective: string;
  dockviewLayout?: unknown;
  openTabs?: WorkspaceTabState[];
  activeTabId: string;
  columnWidths?: number[];
  updatedAtUtc?: string;
}

export interface PickAndOpenResult extends Partial<InitialStateResult> {
  cancelled?: boolean;
  pickedPluginPath?: string;
  suggestedLocProjPath?: string;
}

export interface ExportBuildResultDto {
  outputDir: string;
  outputPath?: string;
  exportedCount: number;
  pexPatchedCount?: number;
  wroteFomod?: boolean;
}

export interface ToastItem {
  id: number;
  kind: 'info' | 'success' | 'warn' | 'error';
  message: string;
}

export interface TranslationUnitRowDto {
  unitId: number;
  stableUnitKey: string;
  formKey: string;
  recordSig: string;
  edid: string;
  subrecordSig: string;
  subrecordIndex: number;
  stringTableKind: string;
  pexSafetyTier: PexSafetyTier;
  sourceText: string;
  targetText: string;
  hitlState: HitlState;
  diffStatus: UpstreamDiffStatus;
  previousSourceText?: string | null;
  qaSeverity: QaSeverity;
  qaReportJson: string;
  speakerFormKey?: string | null;
  questFormKey?: string | null;
  dialFormKey?: string | null;
  fuzDurationMs?: number | null;
  reviewerComment: string;
  containerPath: string;
  updatedAtUtc: string;
  rereadingText?: string;
  queuedForMcp?: boolean;
  mcpQueueNote?: string;
  mcpQueuedAtUtc?: string | null;
}

export interface UnitQueryFilter {
  branchSlug: string;
  offset: number;
  limit: number;
  hitlStates?: HitlState[] | null;
  diffStatuses?: UpstreamDiffStatus[] | null;
  qaSeverities?: QaSeverity[] | null;
  recordSigs?: string[] | null;
  containerPath?: string | null;
  searchQuery?: string | null;
  sortField: string;
  sortDirection: 'ASC' | 'DESC';
  searchMode: SearchMode;
  searchScope: SearchScope;
  caseSensitive: boolean;
  targetPresence: TargetPresenceFilter;
  pexSafetyTiers?: PexSafetyTier[] | null;
  identityFilter?: string | null;
  recordFilter?: string | null;
  sourceFilter?: string | null;
  targetFilter?: string | null;
  onlyQueuedForMcp?: boolean;
}

export interface UnitPageResult {
  totalMatched: number;
  rows: TranslationUnitRowDto[];
  stateCounts: Record<string, number>;
  diffCounts: Record<string, number>;
  qaCounts: Record<string, number>;
  recordCounts?: Record<string, number>;
  queuedMcpCount?: number;
}

export interface UnitContextInspectorDto {
  unit: TranslationUnitRowDto;
  speaker?: { formKey: string; edid: string; displayName: string; gender: string; race: string; voiceType: string } | null;
  quest?: { formKey: string; edid: string; displayName: string } | null;
  topicTitle?: string | null;
  callSiteNote?: string | null;
  dialogueThread: Array<{ unitId: number; speakerName: string; sourceText: string; targetText: string; isCurrent: boolean }>;
  tmMatches: Array<{ tmId: number; sourceText: string; targetText: string; similarity: number; provenance: string; originBranchSlug: string }>;
  glossaryHits: GlossaryTermDto[];
  aiCandidates: Array<{ candidateId: number; unitId: number; jobId: string; providerKind: string; modelId: string; candidateText: string; rationaleNote: string; qaPassed: boolean; qaIssuesJson: string; status: string; createdAtUtc: string }>;
  revisions: Array<{ revId: number; actorKind: string; actorLabel: string; prevState: string; newState: string; prevTargetText: string; newTargetText: string; reason: string; createdAtUtc: string }>;
}

export interface AssetTaskDto {
  assetTaskId: number;
  relativeAssetPath: string;
  assetKind: string;
  sourceSha256: string;
  transcribedSourceText: string;
  approvedTargetText: string;
  qaStatus: string;
  localizedFilePath?: string | null;
  fomodGroupKey: string;
  notes: string;
}

export interface AiPreflightEstimate {
  eligibleUnitCount: number;
  excludedProtectedCount: number;
  excludedPexLockedCount: number;
  batchCount: number;
  estimatedInputTokens: number;
  estimatedOutputTokens: number;
  estimatedCostUsd: number;
  isLocalEndpoint: boolean;
}

export interface DetectedAiEndpointDto {
  id: string;
  label: string;
  providerKind: string;
  endpointOrCommand: string;
  argsTemplate: string;
  availableModels: string[];
  isOnline: boolean;
  hasEnvApiKey: boolean;
  latencyMs: number;
  notes: string;
}

export interface McpToolInfoDto {
  name: string;
  description: string;
  inputSchemaJson: string;
}

export interface AiConnectionProbeResult {
  success: boolean;
  message: string;
  discoveredModels: string[];
  mcpTools: McpToolInfoDto[];
  latencyMs: number;
}

export interface DataOperationPreviewItem {
  unitId: number;
  formKey: string;
  edid: string;
  beforeText: string;
  afterText: string;
  prevState: string;
  nextState: string;
  skippedReason?: string | null;
}

export interface DataOperationResult {
  totalEvaluated: number;
  modifiedCount: number;
  skippedProtectedCount: number;
  skippedQaGuardCount: number;
  dryRun: boolean;
  previews: DataOperationPreviewItem[];
}

export interface PropagateSameSourceResult {
  filledCount: number;
  branchesTouched: number;
}

export interface UndoOperationResult {
  revertedCount: number;
  focusUnitId?: number | null;
  summary: string;
}

export interface ContextMenuState {
  x: number;
  y: number;
  selectedText: string;
  unit?: TranslationUnitRowDto;
}

export type PerspectiveId = 'fast-translation' | 'review-qa' | 'multi-mod' | 'consistency-rules';

export interface ConsistencyVariantDto {
  targetText: string;
  occurrenceCount: number;
  unitIds: number[];
  containers: string[];
  isOfficialBase?: boolean;
}

export interface ConsistencyConflictDto {
  conflictKey: string;
  kind: 'formKeyDivergence' | 'sourceTextDivergence' | 'officialDictionaryDivergence';
  domain: SemanticDomain;
  formKey: string;
  sourceText: string;
  allUnitIds: number[];
  variants: ConsistencyVariantDto[];
}

export interface ConsistencyAuditReport {
  branchSlug: string;
  totalEvaluatedUnits: number;
  formKeyConflictCount: number;
  sourceTextConflictCount: number;
  officialDivergenceCount: number;
  conflicts: ConsistencyConflictDto[];
}

export interface ReplacementMatrixRule {
  name: string;
  enabled: boolean;
  pattern: string;
  replacement: string;
  isRegex: boolean;
  caseSensitive: boolean;
  domainFilter: string;
}

export interface ReplacementMatrixPreset {
  presetId: string;
  displayName: string;
  description: string;
  author: string;
  rules: ReplacementMatrixRule[];
}

export interface ReplacementMatrixResult {
  evaluatedUnits: number;
  modifiedCount: number;
  skippedProtectedCount: number;
  dryRun: boolean;
  previews: Array<{
    unitId: number;
    formKey: string;
    edid: string;
    beforeText: string;
    afterText: string;
    matchedRuleNames: string[];
  }>;
}

export interface BsaEntryDto {
  virtualPath: string;
  extension: string;
  importable: boolean;
}

export interface VoiceAudioResultDto {
  found: boolean;
  playable?: boolean;
  error?: string;
  sourceKind?: 'loose' | 'bsa';
  virtualPath?: string;
  archiveName?: string | null;
  originalFormat?: string;
  hasLipSync?: boolean;
  durationMs?: number;
  sampleRate?: number;
  channels?: number;
  decoderBackend?: string;
  waveformPeaks?: number[];
  audioDataUrl?: string;
  searchedRootsCount?: number;
  expectedHint?: string;
}
