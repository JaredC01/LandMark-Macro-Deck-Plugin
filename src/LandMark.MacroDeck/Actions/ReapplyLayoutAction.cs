using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>Moves every running EVE client back to its spot in LandMark's current layout.</summary>
public sealed class ReapplyLayoutAction(LandMarkClient client) : IActionDefinition, IStateProviderActionDefinition
{
	/// <summary>
	/// Two states only to give a new button a default label ("Reapply layout"): Ready keeps Macro Deck's normal look,
	/// Unavailable is slate like the other buttons while LandMark isn't running.
	/// </summary>
	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new("ready", Strings.States.Ready()) { DefaultAppearance = StateStyles.Plain("Reapply layout") },
		new("unavailable", MacroDeckStrings.States.Unavailable()) { DefaultAppearance = StateStyles.Unavailable("Reapply layout") },
	];

	public string Id => "reapply-layout";

	public LocalizedText Name => Strings.Actions.Reapply.Name();

	public LocalizedText Description => Strings.Actions.Reapply.Description();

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
			var response = await client.SendAsync(new LandMarkRequest { Command = "reapply" }, context.CancellationToken)
				.ConfigureAwait(false);
			return ActionHelpers.ToResult(response);
		}
	}
}
