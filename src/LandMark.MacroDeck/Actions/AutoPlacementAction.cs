using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>Pauses, resumes or toggles LandMark's character-login window moves. A button can show which.</summary>
public sealed class AutoPlacementAction(LandMarkClient client) : IActionDefinition, IStateProviderActionDefinition
{
	private const string ModeParameter = "mode";

	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new("on", MacroDeckStrings.States.On())
		{
			DefaultAppearance = StateStyles.Active(),
		},
		new("paused", MacroDeckStrings.States.Paused()) { DefaultAppearance = StateStyles.Inactive() },
		new("unavailable", MacroDeckStrings.States.Unavailable())
		{
			DefaultAppearance = StateStyles.Unavailable(),
		},
	];

	public string Id => "auto-placement";

	public LocalizedText Name => Strings.Actions.AutoPlacement.Name();

	public LocalizedText Description => Strings.Actions.AutoPlacement.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		ActionParameter.Choice(
			ModeParameter,
			[
				new ActionParameterOption { Value = "toggle", Label = Strings.Actions.AutoPlacement.Mode.Toggle() },
				new ActionParameterOption { Value = "pause", Label = Strings.Actions.AutoPlacement.Mode.Pause() },
				new ActionParameterOption { Value = "resume", Label = Strings.Actions.AutoPlacement.Mode.Resume() },
			],
			label: Strings.Actions.AutoPlacement.Mode.Label(),
			defaultValue: "toggle"),
	];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.Windows;

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public IActionExecutor CreateExecutor() => new Executor(client);

	public async Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		await client.RefreshIfStaleAsync(cancellationToken).ConfigureAwait(false);
		return await StateNow(parameters, cancellationToken).ConfigureAwait(false);
	}

	private Task<ActionStateSnapshot?> StateNow(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		var status = client.Status;
		var active = status == null ? "unavailable" : status.Paused ? "paused" : "on";
		return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(States, active));
	}

	private sealed class Executor(LandMarkClient client) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var command = ActionHelpers.Text(context.Parameters.GetValueOrDefault(ModeParameter)) switch
			{
				"pause" => "pause",
				"resume" => "resume",
				_ => "toggle-pause",
			};

			var response = await client.SendAsync(new LandMarkRequest { Command = command }, context.CancellationToken)
				.ConfigureAwait(false);
			return ActionHelpers.ToResult(response, response == null ? null : response.Paused ? "paused" : "on");
		}
	}
}
