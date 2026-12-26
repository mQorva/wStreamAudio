using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.Streaming;

namespace wStreamAudio.ViewModels;

/// <summary>Hält eine Geräteliste mit Einstellungen, Wiedergabe und Suche im Gleichlauf.</summary>
public sealed class DeviceItemList : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly StreamPipelineCoordinator _pipeline;
    private readonly DeviceDiscovery _discovery;
    private readonly DispatcherQueue _queue;
    private readonly Func<IEnumerable<IDeviceEntry>> _source;

    public ObservableCollection<DeviceItem> Items { get; } = [];

    public DeviceItemList(ISettingsService settings, StreamPipelineCoordinator pipeline, DeviceDiscovery discovery,
        DispatcherQueue queue, Func<IEnumerable<IDeviceEntry>> source)
    {
        (_settings, _pipeline, _discovery, _queue, _source) = (settings, pipeline, discovery, queue, source);
        _settings.Saved += OnSaved;
        _pipeline.DeviceChanged += OnDeviceChanged;
        _discovery.Refreshed += OnRefreshed;
        Update();
    }

    private void OnSaved(object? sender, EventArgs e) => _queue.TryEnqueue(Update);
    private void OnDeviceChanged(object? sender, DeviceKey e) => _queue.TryEnqueue(Update);
    private void OnRefreshed(object? sender, DeviceKind e) => _queue.TryEnqueue(Update);

    public void Update()
    {
        var wanted = _source().ToList();
        // Vorhandene Einträge behalten, damit ein Regler beim Ziehen nicht unter der Maus verschwindet.
        if (!wanted.SequenceEqual(Items.Select(i => i.Entry)))
        {
            var known = Items.ToDictionary(i => i.Entry);
            Items.Clear();
            foreach (var entry in wanted) Items.Add(known.GetValueOrDefault(entry) ?? new DeviceItem(entry, _pipeline, _discovery));
        }
        foreach (var item in Items) item.Refresh();
    }

    /// <summary>Übernimmt die per Ziehen geänderte Reihenfolge.</summary>
    public void SaveOrder()
    {
        for (var i = 0; i < Items.Count; i++) Items[i].Entry.SortOrder = i + 1;
        _settings.NotifyChanged();
    }

    public void Dispose()
    {
        _settings.Saved -= OnSaved;
        _pipeline.DeviceChanged -= OnDeviceChanged;
        _discovery.Refreshed -= OnRefreshed;
    }
}
