using System.Collections.Concurrent;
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
	private readonly ConcurrentDictionary<string, string> _lastUsed = new(StringComparer.Ordinal);
	private readonly object _saveGate = new();
	private Task _saveChain = Task.CompletedTask;
	private IIntegrationStorage? _storage;
	private bool _loaded;

	/// <summary>Reads the saved values once. Safe to call on every (re)connect.</summary>
	public async Task LoadAsync(IIntegrationStorage storage, CancellationToken cancellationToken = default)
	{
		_storage = storage;
		if (_loaded) return;
		_loaded = true;
		try
		{
			var result = await storage.ReadAsync(StorageKey, IsValid, cancellationToken).ConfigureAwait(false);
			if (result.Status != IntegrationStorageReadStatus.Found || string.IsNullOrWhiteSpace(result.Content)) return;
			var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(result.Content) ?? [];
			foreach (var (key, layout) in saved)
			{
				// Anything remembered since starting is newer than what was saved.
				_lastUsed.TryAdd(key, layout);
			}
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.Warning(ex, "Couldn't read the Switch layouts buttons' last-used layouts.");
		}
	}

	/// <summary>The last layout this set had active, or null if it hasn't had one yet.</summary>
	public string? Get(string setKey) => _lastUsed.GetValueOrDefault(setKey);

	/// <summary>Remembers a layout for this set, and saves when it changed.</summary>
	public void Remember(string setKey, string layout)
	{
		if (_lastUsed.TryGetValue(setKey, out var current) && string.Equals(current, layout, StringComparison.Ordinal)) return;
		_lastUsed[setKey] = layout;
		// Saves run one after another, each writing the latest values.
		lock (_saveGate)
		{
			_saveChain = _saveChain.ContinueWith(_ => SaveAsync(), TaskScheduler.Default).Unwrap();
		}
	}

	private async Task SaveAsync()
	{
		if (_storage == null) return;
		try
		{
			var json = JsonSerializer.Serialize(_lastUsed.ToDictionary(kv => kv.Key, kv => kv.Value));
			await _storage.WriteAsync(StorageKey, json, CancellationToken.None).ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			_logger.Warning(ex, "Couldn't save the Switch layouts buttons' last-used layouts.");
		}
	}

	private static bool IsValid(string content)
	{
		try
		{
			return JsonSerializer.Deserialize<Dictionary<string, string>>(content) != null;
		}
		catch (JsonException)
		{
			return false;
		}
	}
}
