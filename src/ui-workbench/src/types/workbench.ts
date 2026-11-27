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

export interface InitialStateResult {
  hasProject: boolean;
  databasePath?: string;
  project?: ProjectSummaryDto;
  glossary?: GlossaryTermDto[];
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
}

export interface UnitPageResult {
  totalMatched: number;
  rows: TranslationUnitRowDto[];
  stateCounts: Record<string, number>;
  diffCounts: Record<string, number>;
  qaCounts: Record<string, number>;
}

export interface UnitContextInspectorDto {
  unit: TranslationUnitRowDto;
  speaker?: {
    formKey: string;
    edid: string;
    displayName: string;
    gender: string;
    race: string;
    voiceType: string;
  } | null;
  quest?: {
    formKey: string;
    edid: string;
    displayName: string;
  } | null;
  topicTitle?: string | null;
  callSiteNote?: string | null;
  dialogueThread: Array<{
    unitId: number;
    speakerName: string;
    sourceText: string;
    targetText: string;
    isCurrent: boolean;
  }>;
  tmMatches: Array<{
    tmId: number;
    sourceText: string;
    targetText: string;
    similarity: number;
    provenance: string;
    originBranchSlug: string;
  }>;
  glossaryHits: GlossaryTermDto[];
  aiCandidates: Array<{
    candidateId: number;
    unitId: number;
    jobId: string;
    providerKind: string;
    modelId: string;
    candidateText: string;
    rationaleNote: string;
    qaPassed: boolean;
    qaIssuesJson: string;
    status: string;
    createdAtUtc: string;
  }>;
  revisions: Array<{
    revId: number;
    actorKind: string;
    actorLabel: string;
    prevState: string;
    newState: string;
    prevTargetText: string;
    newTargetText: string;
    reason: string;
    createdAtUtc: string;
  }>;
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
  excludedPexLocked: number;
  batchCount: number;
  estimatedInputTokens: number;
  estimatedOutputTokens: number;
  estimatedCostUsd: number;
  isLocalEndpoint: boolean;
}
