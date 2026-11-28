using System.Text.Json;
using ModTranslator.Domain.Models;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Batch Data & Spreadsheet Operations

    private DataOperationResult ExecuteFindReplace(JsonElement p)
    {
        FindReplaceRequest req = Deserialize<FindReplaceRequest>(p);
        return RequireStore().ExecuteFindReplace(req);
    }

    private DataOperationResult ExecuteBatchClean(JsonElement p)
    {
        BatchCleanRequest req = Deserialize<BatchCleanRequest>(p);
        return RequireStore().ExecuteBatchClean(req);
    }

    private DataOperationResult ExecuteBulkTransition(JsonElement p)
    {
        BulkStateTransitionRequest req = Deserialize<BulkStateTransitionRequest>(p);
        return RequireStore().ExecuteBulkStateTransition(req);
    }

    private PropagateSameSourceResult ExecutePropagateSameSource(JsonElement p)
    {
        PropagateSameSourceRequest req = Deserialize<PropagateSameSourceRequest>(p);
        return RequireStore().PropagateIdenticalSources(req);
    }

    private DataOperationResult ExecuteFillDown(JsonElement p)
    {
        FillDownRequest req = Deserialize<FillDownRequest>(p);
        return RequireStore().ExecuteFillDown(req);
    }

    private DataOperationResult ExecuteSpreadsheetPaste(JsonElement p)
    {
        SpreadsheetPasteRequest req = Deserialize<SpreadsheetPasteRequest>(p);
        return RequireStore().ExecuteSpreadsheetPaste(req);
    }

    private UndoOperationResult UndoLastOperation(JsonElement p) =>
        RequireStore().UndoLastOperation(GetString(p, "branchSlug"));

    private object ExportSpreadsheetText(JsonElement p)
    {
        string branchSlug = GetString(p, "branchSlug");
        BatchScopeKind scope = Enum.TryParse<BatchScopeKind>(GetString(p, "scope"), true, out var sc) ? sc : BatchScopeKind.CurrentFilter;
        IReadOnlyList<long>? unitIds = p.TryGetProperty("unitIds", out var uEl) && uEl.ValueKind == JsonValueKind.Array
            ? uEl.EnumerateArray().Select(x => x.GetInt64()).ToList()
            : null;
        UnitQueryFilter? filter = p.TryGetProperty("filter", out var fEl) && fEl.ValueKind == JsonValueKind.Object
            ? Deserialize<UnitQueryFilter>(fEl)
            : null;
        char delimiter = string.Equals(GetString(p, "format"), "csv", StringComparison.OrdinalIgnoreCase) ? ',' : '\t';

        IReadOnlyList<TranslationUnitRowDto> units = RequireStore().LoadUnitsForOperation(branchSlug, scope, unitIds, filter);
        string text = InterchangeCodecs.FormatDelimitedTable(units, delimiter, out int count);
        return new { text, count };
    }

    #endregion

    #region Glossary & Database Maintenance

    private object UpsertGlossary(JsonElement p)
    {
        LocProjStore store = RequireStore();
        ProjectSummaryDto proj = store.GetProjectSummary();
        GlossaryTermKind kind = Enum.Parse<GlossaryTermKind>(GetString(p, "termKind"), true);
        string gender = GetString(p, "genderHint");
        store.UpsertGlossaryTerm(
            proj.ProjectId,
            GetString(p, "sourceTerm"),
            GetString(p, "targetTerm"),
            kind,
            string.IsNullOrWhiteSpace(gender) ? "ANY" : gender,
            GetString(p, "notes"));
        return store.LoadAllGlossaryTerms();
    }

    private object DeleteGlossary(JsonElement p)
    {
        LocProjStore store = RequireStore();
        store.DeleteGlossaryTerm(p.GetProperty("termId").GetInt64());
        return store.LoadAllGlossaryTerms();
    }

    private object ImportGlossaryBulk(JsonElement p)
    {
        LocProjStore store = RequireStore();
        ProjectSummaryDto proj = store.GetProjectSummary();
        int count = store.ImportGlossaryLines(proj.ProjectId, GetString(p, "rawText"));
        return new { importedCount = count, glossary = store.LoadAllGlossaryTerms() };
    }

    private object RemoveContainer(JsonElement p)
    {
        LocProjStore store = RequireStore();
        bool removed = store.RemoveContainer(GetString(p, "branchSlug"), GetString(p, "relativePath"));
        return new { removed, project = store.GetProjectSummary() };
    }

    private object OptimizeDatabase()
    {
        long bytes = RequireStore().OptimizeDatabase();
        return new { databaseBytes = bytes };
    }

    #endregion
}
