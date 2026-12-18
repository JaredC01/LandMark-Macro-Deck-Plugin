using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// Switches LandMark to a saved layout and applies it. The layout list comes live from LandMark, and a
/// button can light up while its layout is the active one.
/// </summary>
public sealed class ApplyLayoutAction(LandMarkClient client) : IDynamicOptionsActionDefinition, IStateProviderActionDefinition
{
	private const string LayoutParameter = "layout";

	private static readonly IReadOnlyList<ActionStateDefinition> States =
	[
		new("active", MacroDeckStrings.States.Active())
		{
			DefaultAppearance = StateStyles.Active(),
		},
		new("inactive", MacroDeckStrings.States.Inactive()) { DefaultAppearance = StateStyles.Inactive() },
		new("unavailable", MacroDeckStrings.States.Unavailable())
		{
			DefaultAppearance = StateStyles.Unavailable(),
		},
	];

	public string Id => "apply-layout";

	public LocalizedText Name => Strings.Actions.ApplyLayout.Name();

	public LocalizedText Description => Strings.Actions.ApplyLayout.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		ActionParameter.DynamicChoice(
			LayoutParameter,
			label: Strings.Actions.ApplyLayout.Layout.Label(),
			placeholder: Strings.Actions.ApplyLayout.Layout.Placeholder(),
			required: true),
	];

	public MacroDeckPlatform Platforms => MacroDeckPlatform.Windows;

	public TimeSpan StatePollInterval => TimeSpan.FromSeconds(1);

	public IActionExecutor CreateExecutor() => new Executor(client);

	public async Task<DynamicOptionsResult> GetDynamicOptionsAsync(DynamicOptionsContext context, CancellationToken cancellationToken)
	{
		var status = await client.SendAsync(new LandMarkRequest { Command = "status" }, cancellationToken).ConfigureAwait(false);
		if (status == null)
		{
			return new DynamicOptionsResult { Options = [], Error = Strings.Errors.NotRunning() };
		}

		return new DynamicOptionsResult
		{
			Options = [.. status.Layouts.Select(name => new ActionParameterOption { Value = name, Label = LocalizedText.FromLiteral(name) })],
			CacheSeconds = 5,
		};
	}

	public async Task<ActionStateSnapshot?> GetActionStateAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		await client.RefreshIfStaleAsync(cancellationToken).ConfigureAwait(false);
		return await StateNow(parameters, cancellationToken).ConfigureAwait(false);
	}

	private Task<ActionStateSnapshot?> StateNow(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken)
	{
		// Half-finished drafts arrive here too, so a missing layout is "nothing to report", not an error.
		var layout = ActionHelpers.Text(parameters.GetValueOrDefault(LayoutParameter));
		if (layout == null)
		{
			return Task.FromResult<ActionStateSnapshot?>(null);
		}

		var status = client.Status;
		var active = status == null
			? "unavailable"
			: string.Equals(status.ActiveLayout, layout, StringComparison.OrdinalIgnoreCase) ? "active" : "inactive";
		return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(States, active));
	}

	private sealed class Executor(LandMarkClient client) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			var layout = ActionHelpers.Text(context.Parameters.GetValueOrDefault(LayoutParameter));
			if (layout == null)
			{
				return ActionResult.Failed(ActionErrorCodes.InvalidParameter, Strings.Errors.NoLayoutChosen());
			}

			var response = await client.SendAsync(
				new LandMarkRequest { Command = "apply-layout", Layout = layout },
				context.CancellationToken).ConfigureAwait(false);
			return ActionHelpers.ToResult(response, "active");
		}
	}
}
