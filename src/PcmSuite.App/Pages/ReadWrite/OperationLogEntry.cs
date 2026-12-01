using System;

namespace PcmSuite.App.Pages.ReadWrite;

/// <summary>One line of the operation log: when it was logged, and whether it is engine detail or a message for the person.</summary>
public sealed record OperationLogEntry(DateTime When, bool IsDebug, string Message)
{
    /// <summary>The time, as shown in the log's first column.</summary>
    public string TimeText => this.When.ToString("HH:mm:ss");
}
