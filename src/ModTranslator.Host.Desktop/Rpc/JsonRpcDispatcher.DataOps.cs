using System.Text.Json;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Batch Data Operations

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
