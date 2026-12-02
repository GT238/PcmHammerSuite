using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using PcmSuite.App.Pages.Help;
using PcmSuite.App.Pages.Logs;
using PcmSuite.App.Pages.Settings;
using PcmSuite.App.Services;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.App.Tests;

/// <summary>
/// The Settings page: the projects folder goes through the picker seam, and the 4x switch lands on the connection and
/// is saved (never to the real per-user configuration).
/// </summary>
[Collection("scratch folders")]
public class SettingsViewModelTests : IDisposable
{
    private readonly string? oldData;
    private readonly string? oldDocs;

    public SettingsViewModelTests()
    {
        this.oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        this.oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        string scratch = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", Path.Combine(scratch, "data"));
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", Path.Combine(scratch, "docs"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.oldData);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.oldDocs);
    }

    [Fact]
    public async Task ChoosingAFolder_MovesTheProjectsFolder()
    {
        ConnectionService connection = new ConnectionService(new AppLog());
        ProjectService projects = new ProjectService();
        SettingsViewModel viewModel = new SettingsViewModel(connection, projects);

        string chosen = Path.Combine(Path.GetTempPath(), "PcmSuiteAppTests", "chosen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(chosen);
        viewModel.PickFolder = () => Task.FromResult<string?>(chosen);

        await viewModel.ChooseProjectsFolderCommand.ExecuteAsync(null);

        Assert.Equal(chosen, projects.ProjectsFolder);
        Assert.Contains(chosen, viewModel.ProjectsFolderText);
    }

    [Fact]
    public void TheFourXSwitch_LandsOnTheConnection_AndIsSaved()
    {
        ConnectionService connection = new ConnectionService(new AppLog());
        ProjectService projects = new ProjectService();
        SettingsViewModel viewModel = new SettingsViewModel(connection, projects);

        int saves = 0;
        viewModel.SaveChoice = () => saves++;
        viewModel.Enable4x = !viewModel.Enable4x;

        Assert.Equal(viewModel.Enable4x, connection.Enable4x);
        Assert.Equal(1, saves);
        Assert.Contains("4x", viewModel.Status);
    }
}

/// <summary>The Help page: its pages are written here and searchable; picking a result shows its page.</summary>
public class HelpViewModelTests
{
    [Fact]
    public void ThePages_AreWritten_AndSearchable()
    {
        HelpViewModel viewModel = new HelpViewModel(new AppLog());

        Assert.Contains(viewModel.Topics, t => t == "tuning");
        Assert.Contains(viewModel.Topics, t => t == "about");

        viewModel.SearchText = "checksum";
        Assert.NotEmpty(viewModel.Results);

        // Picking a result shows the page it came from.
        viewModel.ShowTopicOfResult(viewModel.Results[0]);
        Assert.NotEqual(string.Empty, viewModel.PageText);
    }

    [Fact]
    public void NothingFound_IsSaidRatherThanAssumed()
    {
        HelpViewModel viewModel = new HelpViewModel(new AppLog());
        viewModel.SearchText = "xyzzyplugh";
        Assert.Contains(viewModel.Results, r => r.Contains("Nothing found"));
    }
}

/// <summary>The Logs page: the engines' messages, with the debug half behind a toggle.</summary>
public class LogsViewModelTests
{
    [Fact]
    public void TheEntries_Appear_AndTheDebugToggle_FiltersThem()
    {
        AppLog log = new AppLog();
        log.AddUserMessage("Hello from the engine.");
        log.AddDebugMessage("A debug line.");
        LogsViewModel viewModel = new LogsViewModel(log);

        Assert.Contains(viewModel.Lines, line => line.Contains("Hello from the engine."));
        Assert.DoesNotContain(viewModel.Lines, line => line.Contains("A debug line."));

        viewModel.ShowDebug = true;
        Assert.Contains(viewModel.Lines, line => line.Contains("A debug line."));
    }

    [Fact]
    public void AMessageLoggedLater_ArrivesOnThePage()
    {
        AppLog log = new AppLog();
        LogsViewModel viewModel = new LogsViewModel(log);
        log.AddUserMessage("Arrived after the page.");
        Assert.Contains(viewModel.Lines, line => line.Contains("Arrived after the page."));
    }
}
