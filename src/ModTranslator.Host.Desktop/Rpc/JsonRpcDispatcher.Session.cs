using System.Text.Json;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Workspace UI Session Persistence RPCs

    private object GetWorkspaceSessionState()
    {
        WorkspaceSessionState state = WorkspaceSessionStore.Load();
        ProjectWorkspaceSession? activeProjectSession = null;
        if (_store is not null)
        {
            string projectId = _store.GetProjectSummary().ProjectId;
            activeProjectSession = WorkspaceSessionStore.FindProjectSession(state, projectId, _store.DatabasePath);
        }

        return new
        {
            session = state,
            activeProjectSession
        };
    }

    private object SaveProjectWorkspaceSession(JsonElement p)
    {
        string projectId = GetString(p, "projectId");
        if (string.IsNullOrWhiteSpace(projectId) && _store is not null)
            projectId = _store.GetProjectSummary().ProjectId;

        if (string.IsNullOrWhiteSpace(projectId))
            throw new InvalidOperationException("projectId is required to save workspace UI session state.");

        ProjectWorkspaceSession payload = p.TryGetProperty("projectSession", out var psEl)
            ? Deserialize<ProjectWorkspaceSession>(psEl)
            : Deserialize<ProjectWorkspaceSession>(p);

        string knownPath = string.IsNullOrWhiteSpace(payload.LastKnownPath) && _store is not null
            ? _store.DatabasePath
            : payload.LastKnownPath;

        WorkspaceSessionState saved = WorkspaceSessionStore.SaveProjectSession(projectId, payload with { LastKnownPath = knownPath });
        return new { saved = true, layoutVersion = saved.LayoutVersion };
    }

    private object ResetProjectWorkspaceLayout(JsonElement p)
    {
        string projectId = GetString(p, "projectId");
        if (string.IsNullOrWhiteSpace(projectId) && _store is not null)
            projectId = _store.GetProjectSummary().ProjectId;

        if (string.IsNullOrWhiteSpace(projectId))
            return new { reset = false };

        WorkspaceSessionStore.ResetProjectLayout(projectId);
        return new { reset = true };
    }

    #endregion
}
