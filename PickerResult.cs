namespace PickerCancelRepro;

internal sealed class PickerResult
{
    public string Picker { get; set; } = "";
    public bool DialogAppeared { get; set; }
    public bool CompletedWithinTimeout { get; set; }
    public string StatusAfterTrigger { get; set; } = "";
    public bool DialogVisibleAfterTrigger { get; set; }
    public bool OwnerEnabledAfterTrigger { get; set; }
    public bool CleanupNeeded { get; set; }
    public bool CompletedAfterCleanup { get; set; }
    public string FinalStatus { get; set; } = "NotCompleted";
    public string ResultState { get; set; } = "";
    public string? Error { get; set; }
}
