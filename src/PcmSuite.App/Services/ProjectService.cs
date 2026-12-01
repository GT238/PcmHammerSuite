using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.App.Services;

/// <summary>
/// The project the whole app works on, and the folder the projects live in: one folder per vehicle (reads, saved tunes,
/// recordings, notes), on the Tuner's <see cref="ProjectInfo"/>. Reads go in the project's ReadsFolder, tunes saved by the
/// Tune page in its EditsFolder, recordings in its LogsFolder. The open project is remembered where the Tuner remembers its
/// own (AppSettings.LastProject), so it comes back at the next start and the two apps agree about it.
/// </summary>
public sealed class ProjectService
{
    private readonly AppSettings settings;

    public ProjectService()
    {
        this.settings = AppSettings.Load();

        // The project that was open when the app last closed, if it is still there. Opening it here (rather than waiting
        // for a page) is what makes "it remembers the project" true before any page is built.
        if (this.settings.LastProject.Length > 0 && ProjectInfo.Load(this.settings.LastProject) is { } project)
        {
            this.Open(project);
        }
    }

    /// <summary>The open project, or null.</summary>
    public ProjectInfo? Project { get; private set; }

    /// <summary>The projects folder in use: the chosen one, else "PcmSuite Projects" in Documents.</summary>
    public string ProjectsFolder => ProjectsLocation.Root;

    /// <summary>Raised when the open project or the projects folder changes.</summary>
    public event Action? Changed;

    /// <summary>Open a project: its folders are made if missing (an older project may lack one added since), and it is remembered.</summary>
    public void Open(ProjectInfo project)
    {
        project.EnsureFolders();
        this.Project = project;
        this.settings.LastProject = project.ProjectFolder;
        this.settings.Save();
        this.Changed?.Invoke();
    }

    /// <summary>Close the project. It stays on disk; nothing is deleted.</summary>
    public void Close()
    {
        if (this.Project == null)
        {
            return;
        }

        this.Project = null;
        this.settings.LastProject = string.Empty;
        this.settings.Save();
        this.Changed?.Invoke();
    }

    /// <summary>Every project in the projects folder, newest activity first.</summary>
    public IReadOnlyList<ProjectInfo> ListProjects() => ProjectInfo.ListProjects();

    /// <summary>
    /// Make a new project in the projects folder (with the same naming rules the Tuner uses, so the two apps see the same
    /// projects), optionally starting from a BIN, which is copied into reads as the untouched base. Returns it; the caller
    /// opens it when the person is happy with it.
    /// </summary>
    public ProjectInfo Create(ProjectInfo draft, string? startBin = null)
    {
        string baseName = ProjectInfo.SafeFolderName(draft.DisplayName);
        if (baseName.Length == 0)
        {
            baseName = "Project";
        }

        string folder = Path.Combine(ProjectInfo.DefaultProjectsRoot, baseName);
        for (int n = 2; Directory.Exists(folder); n++)
        {
            folder = Path.Combine(ProjectInfo.DefaultProjectsRoot, baseName + "_" + n);
        }

        draft.ProjectFolder = folder;
        draft.Created = DateTime.Now;
        draft.EnsureFolders();

        if (startBin != null && File.Exists(startBin))
        {
            string copy = ProjectInfo.CopyIn(startBin, draft.ReadsFolder);
            draft.BaseBinName = Path.GetRelativePath(folder, copy);
            draft.LastBinName = draft.BaseBinName;
        }

        draft.Save();
        return draft;
    }

    /// <summary>
    /// Use another projects folder from now on (null or empty: back to the standard place). Projects already made stay
    /// where they are; this only changes where new ones go and where the lists look.
    /// </summary>
    public void ChooseProjectsFolder(string? folder)
    {
        ProjectsLocation.Choose(folder);
        this.Changed?.Invoke();
    }
}
