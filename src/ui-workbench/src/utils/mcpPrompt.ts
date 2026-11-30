import type { TranslationUnitRowDto } from '../types/workbench';

/** Builds a compact, LLM-ready MCP prompt snippet for a single translation unit. */
export function buildSingleUnitMcpPrompt(branchSlug: string, unit: TranslationUnitRowDto): string {
  const safeSrc = unit.sourceText.replace(/\r?\n/g, '\\n');
  const noteLine = unit.mcpQueueNote ? `\n- Queue Note: ${unit.mcpQueueNote}` : '';
  return [
    `Translate this unit in Mod Localization Workbench via MCP (branch: ${branchSlug}):`,
    `- unitId: ${unit.unitId}`,
    `- FormKey: ${unit.formKey} | Record: ${unit.recordSig}:${unit.subrecordSig}${unit.edid ? ` | EDID: ${unit.edid}` : ''}`,
    `- Source: "${safeSrc}"${noteLine}`,
    `Use get_unit_context (unitId: ${unit.unitId}), validate_translation_qa, and submit_translation_candidates.`
  ].join('\n');
}

/** Builds a compact, LLM-ready MCP prompt snippet for checked rows or the persistent MCP queue. */
export function buildBatchMcpPrompt(branchSlug: string, unitIds: number[], queuedOnly: boolean): string {
  if (queuedOnly) {
    return [
      `Translate the ${unitIds.length > 0 ? unitIds.length : 'queued'} queued unit(s) in Mod Localization Workbench via MCP (branch: ${branchSlug}):`,
      `Call get_untranslated_batch({ "branchSlug": "${branchSlug}", "onlyQueuedForMcp": true, "limit": 25 })`,
      unitIds.length > 0 ? `or target unitIds: [${unitIds.slice(0, 30).join(', ')}${unitIds.length > 30 ? ', ...' : ''}]` : '',
      `Validate with validate_translation_qa and stage via submit_translation_candidates.`
    ].filter(Boolean).join('\n');
  }

  return [
    `Translate the ${unitIds.length} selected unit(s) in Mod Localization Workbench via MCP (branch: ${branchSlug}):`,
    `Call get_untranslated_batch({ "branchSlug": "${branchSlug}", "unitIds": [${unitIds.slice(0, 30).join(', ')}] })`,
    `Validate with validate_translation_qa and stage via submit_translation_candidates.`
  ].join('\n');
}
