namespace PcmSuite;

/// <summary>
/// The suite's Help tab: its own welcome page, PCM Hammer's help (for Flash and Logger, taken from the PcmHammer source tree at build time),
/// and the Tuner's manual, which the Tuner supplies. The suite only gathers them.
/// </summary>
public static class SuiteHelp
{
    // PCM Hammer's page is copied in by the suite's project; if it is not there, the topic and the questions about it are left out.
    private static readonly bool HasHammerHelp = File.Exists(Path.Combine(AppContext.BaseDirectory, "Help", "PcmHammer-help.html"));

    public static IReadOnlyList<HelpTopic> Topics()
    {
        List<HelpTopic> topics = new() { new HelpTopic("welcome", "Welcome to PcmSuite", "Welcome.html") };
        if (HasHammerHelp)
        {
            topics.Add(new HelpTopic("hammer", "Flash and Logger (PCM Hammer's help)", "PcmHammer-help.html"));
        }

        topics.AddRange(TunerHelp.Topics);
        return topics;
    }

    public static IReadOnlyList<HelpTask> Tasks()
    {
        List<HelpTask> tasks = new(TunerHelp.Tasks)
        {
            new("Record a drive with the Logger", "A typical session, step by step", "welcome", "workflow"),
        };

        if (HasHammerHelp)
        {
            tasks.Add(new("Read or write the PCM", "PCM Hammer's basic operations", "hammer", "basics"));
            tasks.Add(new("Find out which adapters and PCMs are supported", "PCM Hammer's supported devices", "hammer", "devices"));
        }

        tasks.Add(new("Get the kernel files", "Why they are not included", "welcome", "kernels"));
        tasks.Add(new("Connect once for Flash and Logger, and share the project", "One connection, one project", "welcome", "adapter"));
        tasks.Add(new("Check what to do before flashing", "A safety checklist", "welcome", "safety"));
        return tasks;
    }
}
