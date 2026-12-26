using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Interactivity;
using Stardrop.Models;
using Stardrop.Models.Data;
using Stardrop.Utilities;
using Stardrop.Utilities.External;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Stardrop.Views;

public partial class MainWindow
{
    private sealed class QueueItem
    {
        public string Name { get; set; } = "";
        public string UniqueId { get; set; } = "";
        public int Mod { get; set; }
        public int File { get; set; }
        public string Status { get; set; } = "Queued";
        public override string ToString() => $"{Name}  —  {Status}";
    }

    private List<QueueItem>? updates;
    private Window? queueWindow;
    private ListBox? queueList;
    private ProgressBar? queueProgress;
    private TextBlock? transferStatus;
    private CancellationTokenSource? transfer;
    private bool installingUpdate;
    private readonly HashSet<(int Mod, int File)> Cancelled = new();
    private string QueuePath => Path.Combine(Pathing.GetCacheFolderPath(), "download-queue.json");

    private List<QueueItem> Updates => updates ??= File.Exists(QueuePath)
        ? JsonSerializer.Deserialize<List<QueueItem>>(File.ReadAllText(QueuePath)) ?? new()
        : new();

    private void SaveQueue()
    {
        File.WriteAllText(QueuePath + ".tmp", JsonSerializer.Serialize(Updates));
        File.Move(QueuePath + ".tmp", QueuePath, true);
        if (queueList == null) return;
        int selected = queueList.SelectedIndex;
        queueList.Items = Updates.ToArray();
        queueList.SelectedIndex = Math.Min(Math.Max(selected, 0), Updates.Count - 1);
    }

    private async Task QueueUpdates(IEnumerable<Mod> mods)
    {
        var client = Nexus.Client;
        if (client == null) return;
        foreach (var mod in mods.ToArray())
        {
            if (mod.IsFromCollection || mod.GetNexusId() is not int id || string.IsNullOrEmpty(mod.InstallStatus)) continue;
            var file = await client.GetFileByVersion(id, mod.SuggestedVersion, modFlag: mod.GetNexusFlag());
            if (file == null)
            {
                await CreateWarningWindow($"No matching Nexus file for {mod.Name} {mod.SuggestedVersion}.", "OK");
                continue;
            }
            if (!Updates.Any(i => i.Mod == id && i.File == file.Id))
                Updates.Add(new QueueItem { Name = mod.Name, UniqueId = mod.UniqueId, Mod = id, File = file.Id });
        }
        SaveQueue();
        ShowQueue();
        AdvanceQueue();
    }

    private void AdvanceQueue()
    {
        var item = Updates.FirstOrDefault();
        if (item?.Status != "Queued" || transfer != null) return;
        item.Status = "Awaiting Nexus authorization";
        SaveQueue();
        Toolkit.OpenBrowser($"https://www.nexusmods.com/stardewvalley/mods/{item.Mod}?tab=files&file_id={item.File}&nmm=1");
    }

    private void DownloadQueue_Click(object? sender, EventArgs e) => ShowQueue();
    private void DownloadQueue_Click(object? sender, RoutedEventArgs e) => ShowQueue();

    private void ShowQueue()
    {
        if (queueWindow != null) { queueWindow.Activate(); return; }
        queueList = new ListBox { Items = Updates.ToArray(), SelectedIndex = 0, Height = 200 };
        queueProgress = new ProgressBar { Minimum = 0, Maximum = 100 };
        transferStatus = new TextBlock();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (string label in new[] { "Resume / retry", "Pause", "Cancel" })
        {
            var button = new Button { Content = label };
            button.Click += (_, _) => ControlQueue(label);
            buttons.Children.Add(button);
        }
        var layout = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 8 };
        layout.Children.Add(queueList);
        layout.Children.Add(queueProgress);
        layout.Children.Add(transferStatus);
        layout.Children.Add(buttons);
        queueWindow = new Window { Title = "Nexus download queue", Width = 580, SizeToContent = SizeToContent.Height, Content = layout };
        queueWindow.Closed += (_, _) => { queueWindow = null; queueList = null; transferStatus = null; queueProgress = null; };
        queueWindow.Show();
    }

    private void ControlQueue(string action)
    {
        if (queueList?.SelectedItem is not QueueItem item || installingUpdate) return;
        bool first = Updates.FirstOrDefault() == item;
        if (action == "Resume / retry")
        {
            if (first && transfer != null) return;
            item.Status = "Queued";
        }
        else
        {
            if (first) transfer?.Cancel();
            if (action == "Cancel") { Updates.Remove(item); Cancelled.Add((item.Mod, item.File)); }
            else item.Status = "Paused";
        }
        SaveQueue();
        AdvanceQueue();
    }

    private async Task<bool> ProcessQueuedAuthorization(string? link)
    {
        if (Nexus.Client == null || !FreeDownloadProvider.Identify(link, out int mod, out int file)) return false;
        var item = Updates.FirstOrDefault(i => i.Mod == mod && i.File == file);
        if (item == null) return Cancelled.Remove((mod, file));
        if (item != Updates.First() || item.Status == "Paused" || transfer != null) return true;
        using var cancellation = new CancellationTokenSource();
        transfer = cancellation;
        string archive = Path.Combine(Pathing.GetNexusPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var safe = await Nexus.Client.ValidateFileSafety(mod, file);
            cancellation.Token.ThrowIfCancellationRequested();
            if (safe != true) throw new InvalidDataException("Nexus could not confirm that this file is safe.");
            item.Status = "Downloading";
            SaveQueue();
            var elapsed = Stopwatch.StartNew();
            long last = -500;
            using (var stream = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await Nexus.Client.FreeDownloads.DownloadAsync(link!, stream, (bytes, size) =>
                {
                    if (elapsed.ElapsedMilliseconds - last < 250 && bytes != size) return;
                    last = elapsed.ElapsedMilliseconds;
                    if (transferStatus != null) transferStatus.Text = $"{bytes / 1048576d:F1} MiB · {bytes / 1048576d / Math.Max(0.001, elapsed.Elapsed.TotalSeconds):F1} MiB/s";
                    if (queueProgress != null) { queueProgress.IsIndeterminate = size == null; queueProgress.Value = size > 0 ? bytes * 100d / size.Value : 0; }
                }, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            installingUpdate = true;
            item.Status = "Installing";
            SaveQueue();
            var installed = await AddMods(new[] { archive }, replaceWithoutAsking: true, queuedModId: item.UniqueId);
            if (installed.Count == 0) throw new IOException("Installation was declined or the archive had no usable manifest.");
            Updates.Remove(item);
            await GetCachedModUpdates(_viewModel.Mods.ToList(), skipCacheCheck: true);
            _viewModel.EvaluateRequirements();
            _viewModel.UpdateFilter();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            item.Status = error is UnauthorizedAccessException or InvalidDataException ? error.Message :
                "Download or installation failed. Check your connection and available disk space, then retry.";
        }
        finally
        {
            transfer = null;
            installingUpdate = false;
            File.Delete(archive);
            SaveQueue();
        }
        AdvanceQueue();
        return true;
    }
}
