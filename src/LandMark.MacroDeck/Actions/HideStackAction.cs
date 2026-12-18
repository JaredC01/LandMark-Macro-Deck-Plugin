using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// Hide current stack (plugin 0.2.0, needs LandMark 0.5.0): minimizes the running, followed clients of the stack you're
/// in (or the single client, if it isn't stacked), or of the stack or client under the mouse pointer. Nothing else is
/// touched. LandMark decides the target and reports it in its status (stackTarget), so the button can show what a
/// press will hide: Hide stack / Hide client (green, the Minimize all look) or Nothing to hide (gray). There's no
/// toggle: Reapply layout or Show all brings the clients back.
/// </summary>
public sealed class HideStackAction(LandMarkClient client) : IActionDefinition, IStateProviderActionDefinition
{
	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new("hide-stack", Strings.States.HideStack()) { DefaultAppearance = StateStyles.Active("Hide stack") },
		new("hide-client", Strings.States.HideClient()) { DefaultAppearance = StateStyles.Active("Hide client") },
		new("nothing", Strings.States.NothingToHide()) { DefaultAppearance = StateStyles.Inactive("Nothing to hide") },
		new("unavailable", MacroDeckStrings.States.Unavailable()) { DefaultAppearance = StateStyles.Unavailable("Hide current stack") },
	];

	public string Id => "hide-stack";

	public LocalizedText Name => Strings.Actions.HideStack.Name();

	public LocalizedText Description => Strings.Actions.HideStack.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } = [];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.Windows;

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public async Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		await client.RefreshIfStaleAsync(cancellationToken).ConfigureAwait(false);
		return await StateNow(parameters, cancellationToken).ConfigureAwait(false);
	}

	private Task<ActionStateSnapshot?> StateNow(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken) =>
		Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(States, StateOf(client.Status)));

	/// <summary>The button state for LandMark's stackTarget. Unavailable while LandMark isn't running or is older than 0.5.0.</summary>
	internal static string StateOf(LandMarkStatus? status) => status?.StackTarget switch
	{
		"stack" => "hide-stack",
		"client" => "hide-client",
		"none" => "nothing",
		_ => "unavailable",
	};

	public IActionExecutor CreateExecutor() => new Executor(client);

	private sealed class Executor(LandMarkClient client) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			if (client.Status is { StackTarget.Length: 0 })
			{
				return ActionResult.Failed(ActionErrorCodes.Unavailable, Strings.Errors.UpdateLandMarkForHideStack());
			}

			var response = await client.SendAsync(new LandMarkRequest { Command = "hide-stack" }, context.CancellationToken)
				.ConfigureAwait(false);
			// The reply already says what a press would hide now, so the button changes with the press.
			return ActionHelpers.ToResult(response, response is { Ok: true } ? StateOf(response) : null);
		}
	}
}
