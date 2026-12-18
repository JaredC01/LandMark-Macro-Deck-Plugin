using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Serilog;

namespace LandMark.MacroDeck;

/// <summary>A request to the running LandMark. Matches LandMark's own CommandRequest.</summary>
public sealed class LandMarkRequest
{
	public string Command { get; set; } = "";

	public string? Layout { get; set; }

	/// <summary>Character names, for close-clients (LandMark v0.0.14 or later).</summary>
	public List<string>? Characters { get; set; }

	/// <summary>False: Macro Deck shows any error itself, so LandMark doesn't also pop a notification.</summary>
	public bool Notify { get; set; }
}

/// <summary>LandMark's answer and current state. Matches LandMark's own CommandResponse.</summary>
public sealed class LandMarkStatus
{
	public bool Ok { get; set; }

	public string Message { get; set; } = "";

	public string Version { get; set; } = "";

	public string ActiveLayout { get; set; } = "";

	public bool Paused { get; set; }

	public List<string> Layouts { get; set; } = [];

	public int RunningClients { get; set; }

	/// <summary>active (all in front), partial, inactive (all minimized) or none. Empty from LandMark before v0.0.8.</summary>
	public string ClientState { get; set; } = "";

	public int ClientsInFront { get; set; }

	public int ClientsBehind { get; set; }

	public int ClientsMinimized { get; set; }

	/// <summary>Every character LandMark knows. Empty from LandMark before v0.0.14.</summary>
	public List<string> Characters { get; set; } = [];

	/// <summary>Characters whose clients are running and logged in. Empty from LandMark before v0.0.14.</summary>
	public List<string> RunningCharacters { get; set; } = [];

	/// <summary>What Hide current stack would hide right now: stack, client or none. Empty from LandMark before 0.5.0.</summary>
	public string StackTarget { get; set; } = "";
}

/// <summary>
/// Talks to the running LandMark over its private local connection (a named pipe that only the same
/// Windows user can reach), and keeps a cached copy of LandMark's state for button states and variables.
/// </summary>
public sealed class LandMarkClient : IAsyncDisposable
{
	private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
	private static readonly UTF8Encoding Utf8 = new(false);

	private readonly ILogger _logger;
	private readonly object _pollLock = new();
	private CancellationTokenSource? _pollCts;
	private Task? _pollTask;
	private volatile LandMarkStatus? _status;
	private long _nextRequest;
	private long _lastPublished;
	private long _lastSuccess;
	private readonly string _pipeName;

	private void Publish(long sequence, LandMarkStatus? status)
	{
		lock (_pollLock)
		{
			if (sequence <= _lastPublished) return;
			_lastPublished = sequence;
			_status = status;
			if (status != null) _lastSuccess = Environment.TickCount64;
		}
	}

	public LandMarkClient(ILogger logger) : this(logger, PipeName) { }

	internal LandMarkClient(ILogger logger, string pipeName)
	{
		_logger = logger.ForContext<LandMarkClient>();
		_pipeName = pipeName;
	}

	private static string PipeName => "LandMark.Command." + Environment.UserName
#if DEBUG
		+ ".Debug.Demo"
#endif
		;

	/// <summary>The last state LandMark reported, or null when LandMark isn't running.</summary>
	public LandMarkStatus? Status => _status;

	/// <summary>Sends one request. Returns null if LandMark isn't running or didn't answer.</summary>
	public async Task<LandMarkStatus?> SendAsync(LandMarkRequest request, CancellationToken cancellationToken)
	{
		var sequence = Interlocked.Increment(ref _nextRequest);
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(5));
		try
		{
			await using var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut,
				PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
			await pipe.ConnectAsync(1000, timeout.Token).ConfigureAwait(false);

			await using var writer = new StreamWriter(pipe, Utf8, 1024, leaveOpen: true) { AutoFlush = true };
			await writer.WriteLineAsync(JsonSerializer.Serialize(request, Json).AsMemory(), timeout.Token).ConfigureAwait(false);

			using var reader = new StreamReader(pipe, Utf8, false, 1024, leaveOpen: true);
			var line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
			var status = string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<LandMarkStatus>(line, Json);
			Publish(sequence, status);
			return status;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException
			or JsonException or UnauthorizedAccessException)
		{
			Publish(sequence, null);
			return null;
		}
	}

	// Button states are read from the cache. Older than this, a state read asks LandMark again, so a button follows the
	// pointer or a press within one of Macro Deck's state reads instead of waiting for the next background poll.
	internal const int FreshMs = 150;
	private const int FreshWaitMs = 750;
	private Task<LandMarkStatus?>? _refresh;

	/// <summary>
	/// Makes <see cref="Status"/> fresh for a button state: keeps it when it's under <see cref="FreshMs"/> old, else
	/// asks LandMark once, shared by every button reading at the same moment. While LandMark isn't running the
	/// background poll reconnects, so this doesn't wait on a missing pipe. A slow answer leaves the cached state.
	/// </summary>
	public async Task RefreshIfStaleAsync(CancellationToken cancellationToken)
	{
		Task<LandMarkStatus?> task;
		lock (_pollLock)
		{
			if (_status == null || Environment.TickCount64 - _lastSuccess < FreshMs) return;
			if (_refresh == null || _refresh.IsCompleted)
				_refresh = SendAsync(new LandMarkRequest { Command = "status" }, CancellationToken.None);
			task = _refresh;
		}
		try
		{
			await task.WaitAsync(TimeSpan.FromMilliseconds(FreshWaitMs), cancellationToken).ConfigureAwait(false);
		}
		catch (TimeoutException)
		{
			// Keep the cached state; the request still publishes when it answers.
		}
	}

	/// <summary>Starts refreshing the cached state once a second. Safe to call more than once.</summary>
	public void StartPolling()
	{
		lock (_pollLock)
		{
			if (_pollTask != null)
			{
				return;
			}

			_pollCts = new CancellationTokenSource();
			var token = _pollCts.Token;
			_pollTask = Task.Run(() => PollAsync(token), token);
		}
	}

	// A command response contains the same state as a poll. Keep the one-second
	// cadence while connected and cap idle retries at four seconds.
	internal static int PollDelay(int misses, long ageMs) =>
		misses > 0 ? 1000 << Math.Min(misses - 1, 2) : (int)Math.Clamp(1000 - ageMs, 0, 1000);

	private async Task PollAsync(CancellationToken token)
	{
		bool? wasRunning = null;
		int misses = 0;
		while (!token.IsCancellationRequested)
		{
			int delay;
			lock (_pollLock)
			{
				delay = _status == null ? PollDelay(misses, 1000)
					: PollDelay(0, Environment.TickCount64 - _lastSuccess);
			}
			if (delay > 0)
			{
				await Task.Delay(delay, token).ConfigureAwait(false);
				// A button may have refreshed the cache during the delay.
				lock (_pollLock)
				{
					if (_status != null && Environment.TickCount64 - _lastSuccess < 1000) continue;
				}
			}
			try
			{
				var status = await SendAsync(new LandMarkRequest { Command = "status" }, token).ConfigureAwait(false);
				bool running = status != null;
				misses = running ? 0 : Math.Min(misses + 1, 3);
				if (running == wasRunning) continue;
				if (running) _logger.Information("Connected to LandMark {Version}.", status!.Version);
				else _logger.Information("LandMark isn't running.");
				wasRunning = running;
			}
			catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
			catch (Exception ex)
			{
				_logger.Warning(ex, "Checking LandMark's state failed.");
				await Task.Delay(1000, token).ConfigureAwait(false);
			}
		}
	}

	public async Task StopPollingAsync()
	{
		Task? task;
		CancellationTokenSource? source;
		lock (_pollLock)
		{
			source = _pollCts;
			task = _pollTask;
			_pollTask = null;
			_pollCts = null;
		}
		if (source == null) return;
		using (source)
		{
			source.Cancel();
			try
			{
				if (task != null) await task.ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (source.IsCancellationRequested) { }
		}
	}

	public async ValueTask DisposeAsync() => await StopPollingAsync().ConfigureAwait(false);
}
