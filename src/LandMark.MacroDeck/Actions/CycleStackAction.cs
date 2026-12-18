using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// Cycle stacked clients, like LandMark's hotkey: brings the next running client in a stack (the stack of the EVE
/// client that has focus, or the one under the mouse pointer) to the front and gives it focus. Its states, like
/// Reapply's, only give a default label and the slate look while LandMark isn't running. Needs LandMark 0.0.20 or later
/// (pipe command cycle-stack).
/// </summary>
public sealed class CycleStackAction(LandMarkClient client) : IActionDefinition, IStateProviderActionDefinition
{
	/// <summary>
	/// Two states only to give a new button a default label ("Cycle stack"): Ready keeps Macro Deck's normal look,
	/// Unavailable is slate like the other buttons while LandMark isn't running.
	/// </summary>
	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new("ready", Strings.States.Ready()) { DefaultAppearance = StateStyles.Plain("Cycle stack") },
		new("unavailable", MacroDeckStrings.States.Unavailable()) { DefaultAppearance = StateStyles.Unavailable("Cycle stack") },
	];

	public string Id => "cycle-stack";

	public LocalizedText Name => Strings.Actions.CycleStack.Name();

	public LocalizedText Description => Strings.Actions.CycleStack.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } = [];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.Windows;

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public async Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		await client.RefreshIfStaleAsync(cancellationToken).ConfigureAwait(false);
		return await StateNow(parameters, cancellationToken).ConfigureAwait(false);
	}

	private Task<ActionStateSnapshot?> StateNow(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken) =>
		Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(States, client.Status == null ? "unavailable" : "ready"));

	public IActionExecutor CreateExecutor() => new Executor(client);

	private sealed class Executor(LandMarkClient client) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var response = await client.SendAsync(new LandMarkRequest { Command = "cycle-stack" }, context.CancellationToken)
				.ConfigureAwait(false);
			return ActionHelpers.ToResult(response);
		}
	}
}
