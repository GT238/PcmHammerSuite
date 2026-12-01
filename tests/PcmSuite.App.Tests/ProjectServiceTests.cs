using PcmSuite.App.Services;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The project service holds the open project and the projects folder, on the Tuner's ProjectInfo, and remembers the last
/// project where the Tuner remembers its (AppSettings.LastProject). The tests point PCMSUITE_DATA and PCMSUITE_DOCS at a
/// scratch folder, the way the Tuner's own tests do, so nothing here touches real settings or projects. The classes that
/// set those variables share one xunit collection: they run one at a time, because the variables are process-wide.
/// </summary>
[Collection("scratch folders")]
public class ProjectServiceTests : IDisposable
{
    private readonly string scratch;
    private readonly string? oldData;
    private readonly string? oldDocs;

    public ProjectServiceTests()
    {
        this.scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(this.scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(this.scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    [Fact]
    public void AServiceWithoutHistory_StartsEmpty_InTheStandardFolder()
    {
        ProjectService service = new ProjectService();

        Assert.Null(service.Project);
        Assert.Equal(ProjectsLocation.Standard, service.ProjectsFolder);
    }

    [Fact]
    public void Open_CreatesTheFolders_RemembersTheProject_AndRaisesChanged()
    {
        ProjectService service = new ProjectService();
        int changes = 0;
        service.Changed += () => changes++;
        ProjectInfo project = new ProjectInfo { Name = "Commodore", ProjectFolder = Path.Combine(this.scratch, "proj") };

        service.Open(project);

        Assert.Same(project, service.Project);
        Assert.True(Directory.Exists(project.ReadsFolder));
        Assert.True(Directory.Exists(project.EditsFolder));
        Assert.True(Directory.Exists(project.LogsFolder));
        Assert.Equal(project.ProjectFolder, AppSettings.Load().LastProject);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void TheNextService_RestoresTheProjectThatWasOpen()
    {
        ProjectService first = new ProjectService();
        first.Open(first.Create(new ProjectInfo { Name = "Commodore" }));

        ProjectService second = new ProjectService();    // as at the next app start

        Assert.NotNull(second.Project);
        Assert.Equal("Commodore", second.Project!.DisplayName);
        Assert.Equal(first.Project!.ProjectFolder, second.Project.ProjectFolder);
    }

    [Fact]
    public void Close_ClearsTheProject_AndTheMemoryOfIt()
    {
        ProjectService service = new ProjectService();
        service.Open(new ProjectInfo { Name = "Commodore", ProjectFolder = Path.Combine(this.scratch, "proj") });

        service.Close();

        Assert.Null(service.Project);
        Assert.Equal(string.Empty, AppSettings.Load().LastProject);
    }

    [Fact]
    public void Close_WithNothingOpen_DoesNothing()
    {
        ProjectService service = new ProjectService();
        service.Close();
        Assert.Null(service.Project);
    }

    [Fact]
    public void Create_MakesANumberedFolder_AndCopiesAStartBinIntoReads()
    {
        ProjectService service = new ProjectService();
        Directory.CreateDirectory(this.scratch);
        string startBin = Path.Combine(this.scratch, "factory.bin");
        File.WriteAllText(startBin, "pretend PCM contents");

        ProjectInfo created = service.Create(new ProjectInfo { Name = "Commodore VT" }, startBin);
        service.Open(created);

        Assert.StartsWith(ProjectsLocation.Root, created.ProjectFolder);
        Assert.EndsWith("Commodore_VT", created.ProjectFolder);
        string read = Directory.GetFiles(created.ReadsFolder, "*.bin").Single();
        Assert.Equal(Path.GetRelativePath(created.ProjectFolder, read), created.BaseBinName);
        Assert.Equal(created.BaseBinName, created.LastBinName);
        Assert.True(File.ReadAllText(read).Length > 0);

        ProjectInfo again = service.Create(new ProjectInfo { Name = "Commodore VT" });
        Assert.EndsWith("Commodore_VT_2", again.ProjectFolder);    // the name was taken, so it was numbered
    }

    [Fact]
    public void ListProjects_FindsTheProjectsInTheFolder()
    {
        ProjectService service = new ProjectService();
        service.Open(service.Create(new ProjectInfo { Name = "Commodore VT" }));

        Assert.Contains(service.ListProjects(), p => p.DisplayName == "Commodore VT");
    }

    [Fact]
    public void ChooseProjectsFolder_MovesTheProjectsFolder_AndCanBeTakenBack()
    {
        ProjectService service = new ProjectService();
        string chosen = Path.Combine(this.scratch, "elsewhere");
        int changes = 0;
        service.Changed += () => changes++;

        service.ChooseProjectsFolder(chosen);
        Assert.Equal(chosen, service.ProjectsFolder);
        Assert.True(Directory.Exists(chosen));
        Assert.Equal(1, changes);

        service.ChooseProjectsFolder(null);    // back to the standard place
        Assert.Equal(ProjectsLocation.Standard, service.ProjectsFolder);
    }
}
