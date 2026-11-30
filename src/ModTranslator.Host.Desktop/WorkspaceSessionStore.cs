using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModTranslator.Domain.Dictionaries;

using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop;

/// <summary>Persisted per-tab filter/scroll snapshot stored inside <c>workspace.state.json</c>.</summary>
public sealed record WorkspaceTabState(
    string TabId,
    string BranchSlug,
    string ContainerFilter = "",
    string SearchQuery = "",
    string SearchMode = "smart",
    string SearchScope = "all",
    string HitlState = "all",
    string SortField = "unitId",
    string SortDirection = "ASC",
    int PageOffset = 0,
    long? SelectedUnitId = null,
    double ScrollTopPx = 0,
    IReadOnlyList<long>? CheckedUnitIds = null);

/// <summary>Persisted UI layout and session state for one project, keyed by immutable <c>projectId</c>.</summary>
public sealed record ProjectWorkspaceSession(
    string LastKnownPath,
    int LayoutVersion = WorkspaceSessionState.CurrentLayoutVersion,
    string ActivePerspective = "fast-translation",
    JsonElement? DockviewLayout = null,
    IReadOnlyList<WorkspaceTabState>? OpenTabs = null,
    string ActiveTabId = "tab-all",
    IReadOnlyList<int>? ColumnWidths = null,
    string UpdatedAtUtc = "");

/// <summary>Root persisted UI session document stored in <c>data/workspace.state.json</c>, strictly separate from <c>.locproj</c>.</summary>
public sealed record WorkspaceSessionState(
    int SchemaVersion = 1,
    int LayoutVersion = WorkspaceSessionState.CurrentLayoutVersion,
    string? LastActiveProjectId = null,
    string? LastActiveProjectPath = null,
    IReadOnlyList<ActiveDictionaryRef>? ActiveDictionaries = null,
    DictionaryRigorConfig? DictionaryRigor = null,
    Dictionary<string, ProjectWorkspaceSession>? Projects = null)
{
    public const int CurrentLayoutVersion = 1;

    public static WorkspaceSessionState Default { get; } = new(
        SchemaVersion: 1,
        LayoutVersion: CurrentLayoutVersion,
        LastActiveProjectId: null,
        LastActiveProjectPath: null,
        ActiveDictionaries: [],
        DictionaryRigor: DictionaryRigorConfig.Balanced,
        Projects: new Dictionary<string, ProjectWorkspaceSession>(StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// Portable-aware persistence store for <c>workspace.state.json</c> (dockview layouts, tabs, filters, stacked dictionaries).
/// Keyed by project UUID (<c>project_id</c>) with path fallback and <c>layoutVersion</c> safety guards.
/// </summary>
internal static class WorkspaceSessionStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static string SessionFilePath => AppDataPaths.ResolveWorkspaceStatePath();

    /// <summary>Loads <c>workspace.state.json</c> safely, falling back to clean defaults if missing or corrupt.</summary>
    public static WorkspaceSessionState Load()
    {
        try
        {
            if (!File.Exists(SessionFilePath))
                return WorkspaceSessionState.Default;

            WorkspaceSessionState? parsed = JsonSerializer.Deserialize<WorkspaceSessionState>(
                File.ReadAllText(SessionFilePath, Encoding.UTF8), JsonOpts);
            if (parsed is null)
                return WorkspaceSessionState.Default;

            return parsed with
            {
                ActiveDictionaries = parsed.ActiveDictionaries ?? [],
                DictionaryRigor = parsed.DictionaryRigor ?? DictionaryRigorConfig.Balanced,
                Projects = parsed.Projects ?? new Dictionary<string, ProjectWorkspaceSession>(StringComparer.OrdinalIgnoreCase)
            };
        }
        catch
        {
            return WorkspaceSessionState.Default;
        }
    }

    /// <summary>Saves the complete <see cref="WorkspaceSessionState"/> atomically via temp-file swap.</summary>
    public static WorkspaceSessionState Save(WorkspaceSessionState state)
    {
        string? dir = Path.GetDirectoryName(SessionFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = SessionFilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(state, JsonOpts), new UTF8Encoding(false));
        File.Move(tempPath, SessionFilePath, overwrite: true);
        return state;
    }

    /// <summary>Updates one project's session entry keyed by immutable <paramref name="projectId"/>.</summary>
    public static WorkspaceSessionState SaveProjectSession(string projectId, ProjectWorkspaceSession session)
    {
        WorkspaceSessionState current = Load();
        Dictionary<string, ProjectWorkspaceSession> projects = new(
            current.Projects ?? new Dictionary<string, ProjectWorkspaceSession>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

        ProjectWorkspaceSession stamped = session with
        {
            LayoutVersion = WorkspaceSessionState.CurrentLayoutVersion,
            UpdatedAtUtc = DateTime.UtcNow.ToString("O")
        };
        projects[projectId] = stamped;

        return Save(current with
        {
            LastActiveProjectId = projectId,
            LastActiveProjectPath = session.LastKnownPath,
            Projects = projects
        });
    }

    /// <summary>Resolves a project's session by <paramref name="projectId"/> first, falling back to <paramref name="projectPath"/>.</summary>
    public static ProjectWorkspaceSession? FindProjectSession(WorkspaceSessionState state, string projectId, string? projectPath)
    {
        if (state.Projects is null)
            return null;

        if (!string.IsNullOrWhiteSpace(projectId) && state.Projects.TryGetValue(projectId, out ProjectWorkspaceSession? byId))
            return ValidateLayoutVersion(byId);

        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            ProjectWorkspaceSession? byPath = state.Projects.Values.FirstOrDefault(p =>
                string.Equals(p.LastKnownPath, projectPath, StringComparison.OrdinalIgnoreCase));
            if (byPath is not null)
                return ValidateLayoutVersion(byPath);
        }

        return null;
    }

    /// <summary>Clears only the saved dock layout for a project so Dockview resets cleanly without touching project data.</summary>
    public static WorkspaceSessionState ResetProjectLayout(string projectId)
    {
        WorkspaceSessionState current = Load();
        if (current.Projects is null || !current.Projects.TryGetValue(projectId, out ProjectWorkspaceSession? existing))
            return current;

        Dictionary<string, ProjectWorkspaceSession> projects = new(current.Projects, StringComparer.OrdinalIgnoreCase)
        {
            [projectId] = existing with { DockviewLayout = null, LayoutVersion = WorkspaceSessionState.CurrentLayoutVersion }
        };
        return Save(current with { Projects = projects });
    }

    private static ProjectWorkspaceSession ValidateLayoutVersion(ProjectWorkspaceSession session) =>
        session.LayoutVersion == WorkspaceSessionState.CurrentLayoutVersion
            ? session
            : session with { DockviewLayout = null, LayoutVersion = WorkspaceSessionState.CurrentLayoutVersion };
}
