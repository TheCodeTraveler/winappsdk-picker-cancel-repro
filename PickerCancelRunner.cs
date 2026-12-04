using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using Windows.Foundation;

namespace PickerCancelRepro;

sealed class PickerCancelRunner(Form owner, string leg, string outputDirectory)
{
    static readonly TimeSpan dialogAppearTimeout = TimeSpan.FromSeconds(30);
    static readonly TimeSpan afterTriggerTimeout = TimeSpan.FromSeconds(10);
    static readonly JsonSerializerOptions jsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    readonly IntPtr ownerHandle = owner.Handle;

    // Exit codes: 0 = every picker was driven to the end (the assert step judges the leg), 2 = no dialog appeared (infrastructure), 3 = crash.
    public async Task<int> RunAsync()
    {
        var results = new List<PickerResult>();
        string? fatalError = null;

        try
        {
            var windowId = Win32Interop.GetWindowIdFromWindow(ownerHandle);

            results.Add(await DriveAsync("FileSavePicker", CreateFileSavePickerOperation(windowId)));
            if (results[^1].DialogAppeared)
            {
                results.Add(await DriveAsync("FolderPicker", new FolderPicker(windowId).PickSingleFolderAsync()));
            }

            if (results.Count == 2 && results[^1].DialogAppeared)
            {
                results.Add(await DriveAsync("FileOpenPicker", new FileOpenPicker(windowId).PickSingleFileAsync()));
            }
        }
        catch (Exception exception)
        {
            fatalError = exception.ToString();
            Console.Error.WriteLine(fatalError);
        }

        var summary = new
        {
            leg,
            os = RuntimeInformation.OSDescription,
            runtime = RuntimeInformation.FrameworkDescription,
            windowsAppSdkAssembly = typeof(FileSavePicker).Assembly.GetName().ToString(),
            fatalError,
            results
        };
        File.WriteAllText(Path.Combine(outputDirectory, "results.json"), JsonSerializer.Serialize(summary, jsonOptions));

        Console.WriteLine($"D13-REPRO-DONE leg={leg} pickers={results.Count}");

        if (fatalError is not null)
        {
            return 3;
        }

        return results.Count == 3 && results.TrueForAll(result => result.DialogAppeared) ? 0 : 2;
    }

    static IAsyncOperation<PickFileResult> CreateFileSavePickerOperation(Microsoft.UI.WindowId windowId)
    {
        var picker = new FileSavePicker(windowId);
        picker.FileTypeChoices.Add("Text", new List<string> { ".txt" });
        return picker.PickSaveFileAsync();
    }

    async Task<PickerResult> DriveAsync<T>(string pickerName, IAsyncOperation<T> operation) where T : class
    {
        var result = new PickerResult { Picker = pickerName };
        var completionSource = new TaskCompletionSource<AsyncStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

        // The raw Completed event is used because CsWinRT's AsTask(token) completes as soon as Cancel() is called and would hide the bug.
        operation.Completed = (_, status) => completionSource.TrySetResult(status);

        var dialogHandle = await WaitForDialogAsync();
        result.DialogAppeared = dialogHandle != IntPtr.Zero;
        Console.WriteLine($"{leg}/{pickerName}: dialogAppeared={result.DialogAppeared}");

        if (!result.DialogAppeared)
        {
            result.Error = $"No dialog owned by the form appeared within {dialogAppearTimeout.TotalSeconds:0} s.";
            operation.Cancel();
            return result;
        }

        Trigger(operation, dialogHandle);

        result.CompletedWithinTimeout = await WaitForCompletionAsync(completionSource.Task);
        result.StatusAfterTrigger = operation.Status.ToString();
        result.DialogVisibleAfterTrigger = Win32.IsDialogVisible(dialogHandle);
        result.OwnerEnabledAfterTrigger = Win32.IsWindowEnabled(ownerHandle);
        SaveScreenshot($"{pickerName}-after-trigger.png");

        if (!result.CompletedWithinTimeout)
        {
            result.CleanupNeeded = true;
            Win32.PostMessage(dialogHandle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            result.CompletedAfterCleanup = await WaitForCompletionAsync(completionSource.Task);
        }

        if (completionSource.Task.IsCompleted)
        {
            result.FinalStatus = completionSource.Task.Result.ToString();
            result.ResultState = DescribeResult(operation);
        }

        Console.WriteLine($"{leg}/{pickerName}: completedWithinTimeout={result.CompletedWithinTimeout} status={result.StatusAfterTrigger} dialogVisible={result.DialogVisibleAfterTrigger} ownerEnabled={result.OwnerEnabledAfterTrigger} cleanupNeeded={result.CleanupNeeded} finalStatus={result.FinalStatus}");
        return result;
    }

    void Trigger<T>(IAsyncOperation<T> operation, IntPtr dialogHandle)
    {
        switch (leg)
        {
            case "bug":
                operation.Cancel();
                break;
            case "control":
                Win32.PostMessage(dialogHandle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                break;
            case "fix":
                // What the recommended fix does inside the picker: Cancel() also ends the modal dialog.
                operation.Cancel();
                Win32.PostMessage(dialogHandle, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                break;
            default:
                throw new InvalidOperationException($"Unknown leg '{leg}'.");
        }
    }

    async Task<IntPtr> WaitForDialogAsync()
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < dialogAppearTimeout)
        {
            var dialogHandle = Win32.FindVisibleDialogOwnedBy(ownerHandle);
            if (dialogHandle != IntPtr.Zero)
            {
                return dialogHandle;
            }

            await Task.Delay(100);
        }

        return IntPtr.Zero;
    }

    static async Task<bool> WaitForCompletionAsync(Task<AsyncStatus> completionTask) =>
        await Task.WhenAny(completionTask, Task.Delay(afterTriggerTimeout)) == completionTask;

    static string DescribeResult<T>(IAsyncOperation<T> operation)
    {
        try
        {
            return operation.GetResults() is null ? "null" : "value";
        }
        catch (Exception exception)
        {
            return $"threw {exception.GetType().Name}";
        }
    }

    void SaveScreenshot(string fileName)
    {
        // Best effort: a hosted runner without a visible desktop must not fail the leg here, the assertions do that.
        try
        {
            var bounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1024, 768);
            using var bitmap = new Bitmap(bounds.Width, bounds.Height);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(bounds.Location, System.Drawing.Point.Empty, bounds.Size);
            }

            bitmap.Save(Path.Combine(outputDirectory, $"{leg}-{fileName}"));
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Screenshot skipped: {exception.Message}");
        }
    }
}
