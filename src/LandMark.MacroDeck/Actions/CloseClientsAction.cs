using System.Collections.Concurrent;
using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// Closes the characters ticked for this button, the same as clicking each window's close button (never
/// force-closed). It takes two presses: the first arms the button (red, "Press again to close") for a few
/// seconds; a second press in that time closes them. Otherwise it disarms by itself.
/// </summary>
/// <remarks>
/// Macro Deck asks for a button's state by its settings only, not by which button it is, so the armed
/// moment is remembered per set of ticked characters: two buttons with the same characters arm together.
/// </remarks>
public sealed class CloseClientsAction(LandMarkClient client) : IDynamicOptionsActionDefinition, IStateProviderActionDefinition
{
	private const string CharactersParameter = "characters";

	private readonly LandMarkClient _client = client;

	/// <summary>How long the button stays armed after the first press.</summary>
	internal static readonly TimeSpan ConfirmWindow = TimeSpan.FromSeconds(5);

	/// <summary>
	/// How long the button shows Closing… after the second press while any ticked client is still open.
	/// LandMark reports clients still open after about 10 seconds (for example at EVE's quit prompt).
	/// </summary>
	internal static readonly TimeSpan ClosingWindow = TimeSpan.FromSeconds(12);

	// Keyed by the ticked characters (see remarks): when the armed / closing period ends (UTC).
	private readonly ConcurrentDictionary<string, DateTime> _armedUntil = new();
	private readonly ConcurrentDictionary<string, DateTime> _closingUntil = new();

	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new("ready", Strings.States.CloseReady()) { DefaultAppearance = StateStyles.Danger("Close clients") },
		new("confirm", Strings.States.CloseConfirm()) { DefaultAppearance = StateStyles.Confirm("Press again to close") },
		new("closing", Strings.States.Closing()) { DefaultAppearance = StateStyles.Busy("Closing…") },
		new("none-running", Strings.States.NoneRunning()) { DefaultAppearance = StateStyles.Inactive("Not running") },
		new("unavailable", MacroDeckStrings.States.Unavailable()) { DefaultAppearance = StateStyles.Unavailable() },
	];

	public string Id => "close-clients";

	public LocalizedText Name => Strings.Actions.CloseClients.Name();

	public LocalizedText Description => Strings.Actions.CloseClients.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		// No fixed options: Macro Deck fills the list from GetDynamicOptionsAsync, live from LandMark.
		ActionParameter.MultiSelect(
			CharactersParameter,
			options: null,
			label: Strings.Actions.CloseClients.Characters.Label(),
			description: Strings.Actions.CloseClients.Characters.Description(),
			required: true),
	];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.Windows;

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public IActionExecutor CreateExecutor() => new Executor(this);

	public async Task<DynamicOptionsResult> GetDynamicOptionsAsync(DynamicOptionsContext context, CancellationToken cancellationToken)
	{
		var status = await _client.SendAsync(new LandMarkRequest { Command = "status" }, cancellationToken).ConfigureAwait(false);
		if (status == null)
		{
			return new DynamicOptionsResult { Options = [], Error = Strings.Errors.NotRunning() };
		}

		// Every character LandMark knows, plus any running one it hasn't listed yet.
		var names = status.Characters
			.Concat(status.RunningCharacters)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToList();
		if (names.Count == 0 && status.Version.Length > 0 && !SupportsClose(status))
		{
			return new DynamicOptionsResult { Options = [], Error = Strings.Errors.UpdateLandMarkForClose() };
		}

		return new DynamicOptionsResult
		{
			Options = [.. names.Select(name => new ActionParameterOption { Value = name, Label = LocalizedText.FromLiteral(name) })],
			CacheSeconds = 5,
		};
	}

	public async Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		await _client.RefreshIfStaleAsync(cancellationToken).ConfigureAwait(false);
		return await StateNow(parameters, cancellationToken).ConfigureAwait(false);
	}

	private Task<ActionStateSnapshot?> StateNow(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		// Half-finished drafts arrive here too, so no characters is "nothing to report", not an error.
		var names = ActionHelpers.Names(parameters.GetValueOrDefault(CharactersParameter));
		if (names.Count == 0)
		{
			return Task.FromResult<ActionStateSnapshot?>(null);
		}

		return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(States, StateOf(names, _client.Status, DateTime.UtcNow)));
	}

	/// <summary>The button state for these characters right now.</summary>
	internal string StateOf(IReadOnlyList<string> names, LandMarkStatus? status, DateTime now)
	{
		if (status == null)
		{
			return "unavailable";
		}

		var key = Key(names);
		bool anyRunning = RunningOf(names, status).Count > 0;

		if (_closingUntil.TryGetValue(key, out var closingUntil))
		{
			if (now < closingUntil && anyRunning) return "closing";
			_closingUntil.TryRemove(key, out _);
		}

		if (_armedUntil.TryGetValue(key, out var armedUntil))
		{
			if (now < armedUntil && anyRunning) return "confirm";
			_armedUntil.TryRemove(key, out _);
		}

		return anyRunning ? "ready" : "none-running";
	}

	/// <summary>LandMark v0.0.14 and later report their characters and accept close-clients.</summary>
	private static bool SupportsClose(LandMarkStatus status) =>
		Version.TryParse(status.Version.Split('-')[0], out var v) && v >= new Version(0, 0, 14);

	private static List<string> RunningOf(IReadOnlyList<string> names, LandMarkStatus status) =>
		[.. names.Where(n => status.RunningCharacters.Contains(n, StringComparer.OrdinalIgnoreCase))];

	/// <summary>The same key for the same characters, whatever their order or case.</summary>
	private static string Key(IReadOnlyList<string> names) =>
		string.Join("\n", names.Select(n => n.ToUpperInvariant()).Order(StringComparer.Ordinal));

	private sealed class Executor(CloseClientsAction action) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var names = ActionHelpers.Names(context.Parameters.GetValueOrDefault(CharactersParameter));
			if (names.Count == 0)
			{
				return ActionResult.Failed(ActionErrorCodes.InvalidParameter, Strings.Errors.NoCharactersChosen());
			}

			// Fresh state, so the decision matches what LandMark has right now.
			var status = await action._client.SendAsync(new LandMarkRequest { Command = "status" }, context.CancellationToken)
				.ConfigureAwait(false);
			if (status == null)
			{
				return ActionResult.Failed(ActionErrorCodes.NotConnected, Strings.Errors.NotRunning());
			}

			if (!SupportsClose(status))
			{
				return ActionResult.Failed(ActionErrorCodes.Unavailable, Strings.Errors.UpdateLandMarkForClose());
			}

			var now = DateTime.UtcNow;
			var state = action.StateOf(names, status, now);
			var key = Key(names);
			switch (state)
			{
				case "none-running":
				case "closing":
					// Nothing to do: the button already says so.
					return ActionResult.Success(state);

				case "ready":
					// First press: arm the button. LandMark isn't told anything yet.
					action._armedUntil[key] = now + ConfirmWindow;
					return ActionResult.Success("confirm");
			}

			// Second press while armed: close the ticked characters that are running.
			action._armedUntil.TryRemove(key, out _);
			var response = await action._client.SendAsync(
				new LandMarkRequest { Command = "close-clients", Characters = RunningOf(names, status) },
				context.CancellationToken).ConfigureAwait(false);
			if (response is { Ok: true })
			{
				action._closingUntil[key] = DateTime.UtcNow + ClosingWindow;
			}

			return ActionHelpers.ToResult(response, "closing");
		}
	}
}
