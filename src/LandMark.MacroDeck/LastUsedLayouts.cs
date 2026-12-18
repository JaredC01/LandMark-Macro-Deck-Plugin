using System.Text.Json;
using MacroDeck.Sdk.Storage;
using Serilog;

namespace LandMark.MacroDeck;

/// <summary>
/// The last layout each Switch layouts button had active, so a press can bring it back after another layout
/// was used. Keyed by the button's set of layouts (Macro Deck asks for a state by the button's settings, not
/// by button), so buttons with the same layouts share it. Saved in the plugin's Macro Deck storage, so it
/// survives restarts.
/// </summary>
public sealed class LastUsedLayouts(ILogger logger)
{
	private const string StorageKey = "switch-layouts-last-used";

	private readonly ILogger _logger = logger.ForContext<LastUsedLayouts>();
	private readonly object _gate = new();
	private readonly Dictionary<string, string> _pending = new(StringComparer.Ordinal);
	private Dictionary<string, string> _saved = new(StringComparer.Ordinal);
	private Task _saveChain = Task.CompletedTask;
	private IIntegrationStorage? _storage;
	private long _generation;

	/// <summary>Retry incomplete reads and saves on reconnect. Only a verified store can receive writes.</summary>
	public async Task LoadAsync(IIntegrationStorage storage, CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		long generation;
		Task previousSaves;
		lock (_gate)
		{
			if (ReferenceEquals(_storage, storage))
			{
				QueueSave();
				return;
			}

			_storage = null;
			generation = ++_generation;
			previousSaves = _saveChain;
		}

		// The SDK's disconnected placeholder reports Missing even for an existing profile.
		// Keep pending changes in memory until a real store can verify its contents.
		if (ReferenceEquals(storage, UnavailableIntegrationStorage.Instance)) return;

		try
		{
			// A replacement storage handle may refer to the same backing file.
			await previousSaves.WaitAsync(cancellationToken).ConfigureAwait(false);
			var result = await storage.ReadAsync(StorageKey, IsValid, cancellationToken).ConfigureAwait(false);
			cancellationToken.ThrowIfCancellationRequested();
			var saved = result.Status switch
			{
				IntegrationStorageReadStatus.Missing => new Dictionary<string, string>(StringComparer.Ordinal),
				IntegrationStorageReadStatus.Found => Parse(result.Content),
				_ => null,
			};
			if (saved == null)
			{
				_logger.Warning("Couldn't verify the Switch layouts buttons' last-used layouts. Saving is deferred.");
				return;
			}

			lock (_gate)
			{
				if (generation != _generation) return; // A newer connection superseded this read.
				_saved = saved;
				_storage = storage;
				QueueSave();
			}
		}
		// A transport timeout can cancel the read without the caller cancelling initialization.
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			_logger.Warning(ex, "Couldn't read the Switch layouts buttons' last-used layouts.");
		}
	}

	/// <summary>The last layout this set had active, or null if it hasn't had one yet.</summary>
	public string? Get(string setKey)
	{
		lock (_gate) return Current(setKey);
	}

	private string? Current(string setKey) => _pending.GetValueOrDefault(setKey) ?? _saved.GetValueOrDefault(setKey);

	/// <summary>Remembers a layout for this set, and saves when it changed.</summary>
	public void Remember(string setKey, string layout)
	{
		if (string.IsNullOrWhiteSpace(setKey) || string.IsNullOrWhiteSpace(layout)) return;
		lock (_gate)
		{
			// During reconnect the old store's value is only a fallback for Get.
			var current = _storage == null ? _pending.GetValueOrDefault(setKey) : Current(setKey);
			if (string.Equals(current, layout, StringComparison.Ordinal)) return;
			_pending[setKey] = layout;
			QueueSave();
		}
	}

	// Called under _gate. Each queued save takes its snapshot only after the previous write finishes.
	private void QueueSave()
	{
		if (_storage == null || _pending.Count == 0) return;
		var generation = _generation;
		_saveChain = _saveChain.ContinueWith(_ => SaveAsync(generation), TaskScheduler.Default).Unwrap();
	}

	private async Task SaveAsync(long generation)
	{
		IIntegrationStorage storage;
		Dictionary<string, string> snapshot;
		lock (_gate)
		{
			if (generation != _generation || _storage == null || _pending.Count == 0) return;
			storage = _storage;
			snapshot = new(_saved, StringComparer.Ordinal);
			foreach (var (key, layout) in _pending) snapshot[key] = layout;
		}

		try
		{
			await storage.WriteAsync(StorageKey, JsonSerializer.Serialize(snapshot), CancellationToken.None).ConfigureAwait(false);
			lock (_gate)
			{
				if (generation != _generation) return;
				_saved = snapshot;
				// Choices changed during the write still need saving.
				foreach (var (key, layout) in snapshot)
				{
					if (_pending.GetValueOrDefault(key) == layout) _pending.Remove(key);
				}
			}
		}
		catch (Exception ex)
		{
			_logger.Warning(ex, "Couldn't save the Switch layouts buttons' last-used layouts.");
		}
	}

	private static bool IsValid(string content) => Parse(content) != null;

	private static Dictionary<string, string>? Parse(string? content)
	{
		if (string.IsNullOrWhiteSpace(content)) return null;
		try
		{
			var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(content);
			return saved != null && saved.All(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
				? saved : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}
}
