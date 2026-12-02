using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.App.Services;
using PcmSuite.Tune;

namespace PcmSuite.App.Pages.Help;

/// <summary>
/// The Help page. Two kinds of topic: the manuals that ship with the app (PCM Hammer's — which cover its Flash and
/// Logger — and the Tuner's own), shown as the HTML they were written in, and the app's own pages, written here as
/// plain text. The search covers both; picking a result opens the page it came from.
/// </summary>
public partial class HelpViewModel : ObservableObject
{
    private readonly Dictionary<string, string> pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> pageTitles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> manualTopics = new(StringComparer.OrdinalIgnoreCase);
    private readonly AppLog log;

    public HelpViewModel(AppLog log)
    {
        this.log = log;
        this.Index = new HelpSearch();
        this.WriteAppPages();
        this.AddManual("pcmhammer", "Flash and Logger (PCM Hammer's manual)", "Help/PcmHammer-help.html");
        this.AddManual("tuner", "The Tuner (manual)", "Help/Tuner.html");

        foreach (string topic in this.pageTitles.Keys)
        {
            this.Topics.Add(topic);
        }

        this.SelectedTopic = this.Topics.FirstOrDefault();
    }

    public HelpSearch Index { get; }

    public ObservableCollection<string> Topics { get; } = new();

    public ObservableCollection<string> Results { get; } = new();

    [ObservableProperty]
    public partial string? SelectedTopic { get; set; }

    /// <summary>The text of the selected topic when it is one of the app's own pages; empty for a manual.</summary>
    [ObservableProperty]
    public partial string PageText { get; set; } = string.Empty;

    /// <summary>The HTML document of the selected topic when it is a manual; null for the app's own pages.</summary>
    [ObservableProperty]
    public partial string? PageHtml { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    partial void OnSelectedTopicChanged(string? value)
    {
        if (value != null && this.pages.TryGetValue(value, out string? text))
        {
            this.PageHtml = this.manualTopics.Contains(value) ? text : null;
            this.PageText = this.PageHtml == null ? text : string.Empty;
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        this.Results.Clear();
        if (value.Trim().Length == 0)
        {
            return;
        }

        foreach (HelpHit hit in this.Index.Search(value))
        {
            this.Results.Add(hit.Section.TopicTitle + ": " + hit.Snippet);
        }

        if (this.Results.Count == 0)
        {
            this.Results.Add("Nothing found for '" + value + "'.");
        }
    }

    /// <summary>The topic a search result came from: picking it shows the whole page.</summary>
    public void ShowTopicOfResult(string result)
    {
        string topicTitle = result.Split(':')[0];
        string? topic = this.pageTitles.FirstOrDefault(p => p.Value == topicTitle).Key;
        if (topic != null)
        {
            this.SelectedTopic = topic;
        }
    }

    /// <summary>The About and credits button on the topics list.</summary>
    [RelayCommand]
    private void ShowTopic(string topic)
    {
        if (this.pages.ContainsKey(topic))
        {
            this.SelectedTopic = topic;
        }
    }

    /// <summary>A manual shipped beside the exe, shown as HTML and searchable like the app's own pages.</summary>
    private void AddManual(string topic, string title, string relativePath)
    {
        this.manualTopics.Add(topic);
        try
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, relativePath);
            if (!File.Exists(path))
            {
                this.pageTitles[topic] = title;
                this.pages[topic] = title + " — the manual file is missing from this installation (" + relativePath + ").";
                return;
            }

            string html = File.ReadAllText(path);
            this.pageTitles[topic] = title;
            this.pages[topic] = html;
            this.Index.AddPage(topic, title, html);
        }
        catch (Exception exception)
        {
            this.pageTitles[topic] = title;
            this.pages[topic] = "The manual could not be read: " + exception.Message;
        }
    }

    private void WriteAppPages()
    {
        this.Add("about", "About PcmSuite", $"""
            <h1>About PcmSuite</h1>
            <p>{this.log.BuildDetails}</p>
            <p>PcmSuite is one app over two engines: PCM Hammer's PcmLibrary (the interface, reading, writing, kernels
            and logging) and the Tuner's engine (definitions, the BIN and XDF, checksums, the GM check). The Vehicle
            page owns the interface and the project; Read and write and the Tune page work on what it finds; the Logger
            page watches the engine run and hands its readings to the tables.</p>
            <h2>Credits</h2>
            <p>Built on PCM Hammer and on the Tuner, both open source, and on the Avalonia UI. The GM calibration
            records used by the check come with the Tuner. This app's own credits go to the owners of the cars it has
            been tuned on.</p>
            """);
        this.Add("vehicle", "The Vehicle page", """
            <h1>The Vehicle page</h1>
            <p>Connect first: Connect uses the interface from last time; Choose interface lets you pick. The details
            (VIN, operating system, calibration ID) are read from the PCM in the same connect, so the rest of the app
            already knows what it is talking to.</p>
            <p>Then the project: one folder per vehicle, holding its reads, saved tunes, logs and notes. Open one from
            the list, or make a new one. "The BIN to tune" on this page picks which BIN the Tune page works on.</p>
            <p>If the PCM stops answering: Disconnect, then Connect again. Re-initialize resets the interface without
            closing it, which is what a shared interface usually needs.</p>
            """);
        this.Add("readwrite", "Read and write", """
            <h1>Read and write</h1>
            <p>Read saves a full copy of the PCM into the project's reads folder. Verify reads it again and compares.
            Write takes a BIN from the project (a read, or a tune saved by the Tune page) and writes it back.</p>
            <p>Writing needs the PCM's kernels; they load beside the app. After a kernel operation the PCM restarts -
            allow about ten seconds before the next exchange.</p>
            <p>4x read/write (on the Settings page) runs four times faster once the PCM agrees to it. A cancelled write
            leaves the PCM recoverable; keep the car powered while it runs.</p>
            """);
        this.Add("logging", "Logging", """
            <h1>Logging</h1>
            <p>The Logger page prepares itself when the interface connects: it lists the parameters this PCM supports.
            Apply a profile (Overview, Fuel Trims, VE Tuning...) or tick parameters, then Start logging. Record to the
            project writes a CSV into the project's logs folder.</p>
            <p>Clicking the chart shows or hides traces; hiding a trace does not stop it being logged or recorded.
            Reading trouble codes borrows the bus for a few seconds and logging carries on afterwards.</p>
            <p>On the Tune page, the Live toggle marks which cell of the table the engine is in right now; the Log map
            lays a recorded log over the whole table.</p>
            """);
        this.Add("tuning", "The Tune page", """
            <h1>The Tune page</h1>
            <p>The BIN being tuned is chosen on the Vehicle page, with the project. The page lists the XDF's tables:
            click one to open it. Click a cell, drag or Shift+click for a block; headings select a row or column.</p>
            <p>Typing edits a cell; Enter commits and moves down; Shift+Enter fills the whole block with the typed
            value. Double click puts a cell into edit. +/- nudge by the smallest step the BIN can hold. Undo and Redo
            are per table; History lists every edit and can undo back to any of them.</p>
            <p>Interpolate and Smooth work on a block. Scale multiplies the selection (or the whole table). Copy table
            puts the table with its axes on the clipboard as spreadsheet text; Ctrl+C copies just the selection and
            Ctrl+V pastes into it.</p>
            <p>Save As writes the edits with the checksums corrected, shows the GM check, and then the file can be sent
            straight to Read and write. Binary patches apply and take back in memory. Swap segments copies whole
            calibration segments from a donor BIN; Copy tables from a similar BIN places tables the engine found.</p>
            """);
        this.Add("checksums", "Checksums and the GM check", """
            <h1>Checksums and the GM check</h1>
            <p>A BIN carries checksums the PCM checks at power-up. Save As corrects them, then reports what it found:
            only a BIN the validator accepts is offered to Read and write.</p>
            <p>The GM check compares each calibration segment against GM's own record for its part number. "Matches GM"
            means stock as far as GM's records go; "Not stock" in orange means a segment differs - which is exactly
            what a tune should do, but it is worth knowing before you flash. A segment with no record is reported as
            such, not guessed.</p>
            <p>Check checksums looks at the BIN as it stands right now, unsaved edits included, without changing it.</p>
            """);
        this.Add("troubleshooting", "When something does not work", """
            <h1>When something does not work</h1>
            <p>The interface does not open: check it is plugged in, then Choose interface and pick it again.</p>
            <p>Connected but the PCM does not answer: the shared interface sometimes needs Re-initialize (Vehicle
            page). The System Logs page shows what was actually sent and received.</p>
            <p>Logging starts but stays at zero: the DPID stream may not have opened - Stop, then Start again. If a
            table cannot be traced live, its axis values are probably stored in the BIN rather than the XDF; the page
            says so.</p>
            <p>An XDF was not found: the part numbers in the BIN name it. Put an XDF whose file name carries one of
            those numbers into the project folder or the XDF library (Documents\PcmSuite Projects\XDFs), or pick one
            on the Vehicle page.</p>
            """);
    }

    private void Add(string topic, string title, string html)
    {
        this.pageTitles[topic] = title;
        this.pages[topic] = Regex.Replace(html, "<[^>]+>", "\r\n").Replace("\r\n\r\n\r\n", "\r\n\r\n").Trim();
        this.Index.AddPage(topic, title, html);
    }
}
