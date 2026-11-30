using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// Minimizes every EVE client, or restores them and brings them all to the front. A button following it
/// shows what a press will do: Show all (green), Show remaining (light green), or Hide all (no background)
/// in Toggle mode; the Minimize all and Restore all modes are green until there's nothing left to do.
/// </summary>
public sealed class ClientVisibilityAction(LandMarkClient client) : IActionDefinition, IStateProviderActionDefinition
{
	private const string ModeParameter = "mode";

	// What a press will do, by mode. Green: pressing does something. No background: nothing left to do.
	// State names are localized; the default button-face labels are plain text (the SDK's appearance label
	// is a plain string), and users can change them like any label.
	private static ActionStateDefinition ShowAll() =>
		new("show-all", Strings.States.ShowAll()) { DefaultAppearance = StateStyles.Active("Show all") };

	private static ActionStateDefinition ShowRest() =>
		new("show-rest", Strings.States.ShowRest()) { DefaultAppearance = StateStyles.ActiveLight("Show remaining") };

	private static ActionStateDefinition HideAll(bool green) =>
		new("hide-all", Strings.States.HideAll())
		{
			DefaultAppearance = green
				? StateStyles.Active("Hide all")
				: StateStyles.Inactive("Hide all"),
		};

	private static ActionStateDefinition AllShown() =>
		new("all-shown", Strings.States.AllShown()) { DefaultAppearance = StateStyles.Inactive("All shown") };

	private static ActionStateDefinition AllHidden() =>
		new("all-hidden", Strings.States.AllHidden()) { DefaultAppearance = StateStyles.Inactive("All hidden") };

	private static ActionStateDefinition Unavailable() =>
		new("unavailable", MacroDeckStrings.States.Unavailable()) { DefaultAppearance = StateStyles.Unavailable() };

	internal static IReadOnlyList<ActionStateDefinition> StatesFor(string mode) => mode switch
	{
		"minimize" => [HideAll(green: true), AllHidden(), Unavailable()],
		"restore" => [ShowAll(), ShowRest(), AllShown(), Unavailable()],
		_ => [ShowAll(), ShowRest(), HideAll(green: false), Unavailable()],
	};

	public string Id => "client-visibility";

	public LocalizedText Name => Strings.Actions.ClientVisibility.Name();

	public LocalizedText Description => Strings.Actions.ClientVisibility.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		ActionParameter.Choice(
			ModeParameter,
			[
				new ActionParameterOption { Value = "toggle", Label = Strings.Actions.ClientVisibility.Mode.Toggle() },
				new ActionParameterOption { Value = "minimize", Label = Strings.Actions.ClientVisibility.Mode.Minimize() },
				new ActionParameterOption { Value = "restore", Label = Strings.Actions.ClientVisibility.Mode.Restore() },
			],
			label: Strings.Actions.ClientVisibility.Mode.Label(),
			defaultValue: "toggle"),
	];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.Windows;

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public IActionExecutor CreateExecutor() => new Executor(client);

	public Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		var mode = ModeOf(parameters);
		return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(StatesFor(mode), StateOf(client.Status, mode)));
	}

	private static string ModeOf(IReadOnlyDictionary<string, object?> parameters) =>
		ActionHelpers.Text(parameters.GetValueOrDefault(ModeParameter)) ?? "toggle";

	/// <summary>
	/// The button state for LandMark's reported client state (active = all in front, partial, inactive = all
	/// hidden, none = no clients), named for what a press will do in this mode.
	/// </summary>
	internal static string StateOf(LandMarkStatus? status, string mode)
	{
		var state = status?.ClientState;
		if (string.IsNullOrEmpty(state)) return "unavailable";
		bool allFront = state == "active", someFront = state == "partial";
		return mode switch
		{
			"minimize" => allFront || someFront ? "hide-all" : "all-hidden",
			"restore" => allFront ? "all-shown" : someFront ? "show-rest" : "show-all",
			_ => allFront ? "hide-all" : someFront ? "show-rest" : "show-all",
		};
	}

	private sealed class Executor(LandMarkClient client) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var mode = ActionHelpers.Text(context.Parameters.GetValueOrDefault(ModeParameter)) ?? "toggle";
			var before = StateOf(client.Status, mode);
			var (command, expected) = mode switch
			{
				"minimize" => ("minimize-all", "all-hidden"),
				"restore" => ("restore-all", "all-shown"),
				// Do exactly what the button shows, rather than letting LandMark re-decide at the moment of
				// the press: "Hide all" minimizes; "Show all" / "Show remaining" restores.
				_ => before == "hide-all" ? ("minimize-all", "show-all") : ("restore-all", "hide-all"),
			};

			var response = await client.SendAsync(new LandMarkRequest { Command = command }, context.CancellationToken)
				.ConfigureAwait(false);
			if (response != null && response.Ok && response.ClientState.Length == 0)
			{
				return ActionResult.Failed(ActionErrorCodes.Unavailable, Strings.Errors.UpdateLandMark());
			}

			return ActionHelpers.ToResult(response, expected);
		}
	}
}
