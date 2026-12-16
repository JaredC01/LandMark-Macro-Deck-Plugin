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

	public LandMarkClient(ILogger logger) => _logger = logger.ForContext<LandMarkClient>();

	private static string PipeName => "LandMark.Command." + Environment.UserName;

	/// <summary>The last state LandMark reported, or null when LandMark isn't running.</summary>
	public LandMarkStatus? Status => _status;

	/// <summary>Sends one request. Returns null if LandMark isn't running or didn't answer.</summary>
	public async Task<LandMarkStatus?> SendAsync(LandMarkRequest request, CancellationToken cancellationToken)
	{
		using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeout.CancelAfter(TimeSpan.FromSeconds(5));
		try
		{
			await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut,
				PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
			await pipe.ConnectAsync(1000, timeout.Token).ConfigureAwait(false);

			await using var writer = new StreamWriter(pipe, Utf8, 1024, leaveOpen: true) { AutoFlush = true };
			await writer.WriteLineAsync(JsonSerializer.Serialize(request, Json).AsMemory(), timeout.Token).ConfigureAwait(false);

			using var reader = new StreamReader(pipe, Utf8, false, 1024, leaveOpen: true);
			var line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
			var status = string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<LandMarkStatus>(line, Json);
			_status = status;
			return status;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException
			or JsonException or UnauthorizedAccessException)
		{
			_status = null;
			return null;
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

	private async Task PollAsync(CancellationToken cancellationToken)
	{
		bool? wasRunning = null;
		while (!cancellationToken.IsCancellationRequested)
		{
			try
			{
				var status = await SendAsync(new LandMarkRequest { Command = "status" }, cancellationToken).ConfigureAwait(false);
				bool running = status != null;
				if (running != wasRunning)
				{
					if (running)
					{
						_logger.Information("Connected to LandMark {Version}.", status!.Version);
					}
					else
					{
						_logger.Information("LandMark isn't running.");
					}

					wasRunning = running;
				}

				await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (Exception ex)
			{
				_logger.Warning(ex, "Checking LandMark's state failed.");
			}
		}
	}

	public async Task StopPollingAsync()
	{
		Task? task;
		lock (_pollLock)
		{
			_pollCts?.Cancel();
			task = _pollTask;
			_pollTask = null;
		}

		if (task != null)
		{
			try
			{
				await task.ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
			}
		}

		lock (_pollLock)
		{
			_pollCts?.Dispose();
			_pollCts = null;
		}
	}

	public async ValueTask DisposeAsync() => await StopPollingAsync().ConfigureAwait(false);
}
