using LandMark.MacroDeck.Actions;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;
using MacroDeck.Sdk.Variables;
using Serilog;

namespace LandMark.MacroDeck;

/// <summary>
/// LandMark for Macro Deck: actions to apply, switch, reapply and pause LandMark layouts, show or
/// minimize clients, and close chosen clients (two presses), plus variables
/// with LandMark's current state. Everything goes through LandMark's private local connection.
/// </summary>
public sealed class PluginIntegration : IPluginIntegration, IVariableProvider, IAsyncDisposable
{
	private static readonly TimeSpan Refresh = TimeSpan.FromSeconds(2);

	private readonly ILogger _logger;
	private readonly LandMarkClient _client;
	private readonly LastUsedLayouts _lastUsed;

	public PluginIntegration(ILogger logger)
	{
		_logger = logger.ForContext<PluginIntegration>();
		_client = new LandMarkClient(logger);
		_lastUsed = new LastUsedLayouts(logger);
		Actions =
		[
			new ApplyLayoutAction(_client),
			new ReapplyLayoutAction(_client),
			new CycleStackAction(_client),
			new HideStackAction(_client),
			new AutoPlacementAction(_client),
			new ClientVisibilityAction(_client),
			new CloseClientsAction(_client),
			new SwitchLayoutsAction(_client, _lastUsed),
		];
	}

	public IReadOnlyList<IActionDefinition> Actions { get; }

	public IReadOnlyList<VariableDefinition> Variables { get; } =
	[
		VariableDefinition.Eager("landmark_active_layout", VariableType.Text, refreshInterval: Refresh) with { Id = "active-layout" },
		VariableDefinition.Eager("landmark_paused", VariableType.Boolean, refreshInterval: Refresh) with { Id = "paused" },
		VariableDefinition.Eager("landmark_running", VariableType.Boolean, refreshInterval: Refresh) with { Id = "running" },
		VariableDefinition.Eager("landmark_clients", VariableType.Numeric, decimalPlaces: 0, refreshInterval: Refresh) with { Id = "clients" },
		VariableDefinition.Eager("landmark_clients_visible", VariableType.Numeric, decimalPlaces: 0, refreshInterval: Refresh) with { Id = "clients-visible" },
		VariableDefinition.Eager("landmark_clients_minimized", VariableType.Numeric, decimalPlaces: 0, refreshInterval: Refresh) with { Id = "clients-minimized" },
		VariableDefinition.Eager("landmark_clients_behind", VariableType.Numeric, decimalPlaces: 0, refreshInterval: Refresh) with { Id = "clients-behind" },
	];

	/// <summary>Runs on every (re)connect, so starting the poller has to be safe to repeat.</summary>
	public async Task InitializeAsync(IIntegrationContext context)
	{
		await _lastUsed.LoadAsync(context.Storage).ConfigureAwait(false);
		_client.StartPolling();
		_logger.Information("LandMark plugin initialized.");
	}

	public Task ShutdownAsync() => _client.StopPollingAsync();

	/// <summary>Stops the poller if the host disposes the integration without calling ShutdownAsync.</summary>
	public ValueTask DisposeAsync() => _client.DisposeAsync();

	public ValueTask<VariableReading> ReadAsync(string localId, CancellationToken cancellationToken = default)
	{
		var status = _client.Status;
		var reading = localId switch
		{
			"running" => VariableReading.Of(status != null),
			"active-layout" when status != null => VariableReading.Of(status.ActiveLayout),
			"paused" when status != null => VariableReading.Of(status.Paused),
			"clients" when status != null => VariableReading.Of(status.RunningClients),
			"clients-visible" when status != null && status.ClientState.Length > 0 => VariableReading.Of(status.ClientsInFront),
			"clients-minimized" when status != null && status.ClientState.Length > 0 => VariableReading.Of(status.ClientsMinimized),
			"clients-behind" when status != null && status.ClientState.Length > 0 => VariableReading.Of(status.ClientsBehind),
			_ => VariableReading.Unavailable,
		};
		return ValueTask.FromResult(reading);
	}
}
