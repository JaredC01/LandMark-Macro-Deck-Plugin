using MacroDeck.Localization;
using MacroDeck.Sdk;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// Switches LandMark layouts from one button, in one of four modes:
/// <list type="bullet">
/// <item>Toggle between two layouts (A and B).</item>
/// <item>Cycle through the ticked layouts, in LandMark's tab order, wrapping around.</item>
/// <item>Next / Previous layout, through all layouts in tab order (no states).</item>
/// </list>
/// Toggle and Cycle buttons show the active layout's name with position dots (⚫ ⚪ …, or "n of N" above 5)
/// in green. When none of their layouts is active they turn gray and show the one they last had active,
/// which is what a press brings back.
/// </summary>
public sealed class SwitchLayoutsAction(LandMarkClient client, LastUsedLayouts lastUsed)
	: IDynamicOptionsActionDefinition, IStateProviderActionDefinition
{
	private const string ModeParameter = "mode";
	private const string LayoutAParameter = "layout-a";
	private const string LayoutBParameter = "layout-b";
	private const string LayoutsParameter = "layouts";

	/// <summary>Up to this many layouts are shown as dots; more are shown as a count.</summary>
	internal const int MaxDots = 5;

	// Medium black / white circles (U+26AB / U+26AA): the one pair that's the same size in Segoe UI, Inter
	// and Arial (● / ○ and ◉ / ○ aren't in Segoe UI). U+FE0E asks for plain text rather than color emoji,
	// so the dots take the label's color. Macro Deck draws labels in a browser engine, which honors it.
	internal const string ActiveDot = "⚫︎";
	internal const string OtherDot = "⚪︎";

	private readonly LandMarkClient _client = client;
	private readonly LastUsedLayouts _lastUsed = lastUsed;

	public string Id => "switch-layouts";

	public LocalizedText Name => Strings.Actions.SwitchLayouts.Name();

	public LocalizedText Description => Strings.Actions.SwitchLayouts.Description();

	public IReadOnlyList<ActionParameter> Parameters { get; } =
	[
		ActionParameter.Choice(
			ModeParameter,
			[
				new ActionParameterOption { Value = "toggle", Label = Strings.Actions.SwitchLayouts.Mode.Toggle() },
				new ActionParameterOption { Value = "cycle", Label = Strings.Actions.SwitchLayouts.Mode.Cycle() },
				new ActionParameterOption { Value = "next", Label = Strings.Actions.SwitchLayouts.Mode.Next() },
				new ActionParameterOption { Value = "previous", Label = Strings.Actions.SwitchLayouts.Mode.Previous() },
			],
			label: Strings.Actions.SwitchLayouts.Mode.Label(),
			defaultValue: "toggle"),
		ActionParameter.DynamicChoice(
			LayoutAParameter,
			label: Strings.Actions.SwitchLayouts.LayoutA.Label(),
			placeholder: Strings.Actions.ApplyLayout.Layout.Placeholder())
			.OnlyWhen(ModeParameter, "toggle"),
		ActionParameter.DynamicChoice(
			LayoutBParameter,
			label: Strings.Actions.SwitchLayouts.LayoutB.Label(),
			placeholder: Strings.Actions.ApplyLayout.Layout.Placeholder())
			.OnlyWhen(ModeParameter, "toggle"),
		ActionParameter.MultiSelect(
			LayoutsParameter,
			options: null,
			label: Strings.Actions.SwitchLayouts.Layouts.Label(),
			description: Strings.Actions.SwitchLayouts.Layouts.Description())
			.OnlyWhen(ModeParameter, "cycle"),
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

		return new DynamicOptionsResult
		{
			Options = [.. status.Layouts.Select(name => new ActionParameterOption { Value = name, Label = LocalizedText.FromLiteral(name) })],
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
		var mode = ModeOf(parameters);
		if (mode is not ("toggle" or "cycle"))
		{
			// Next / Previous buttons have no state: the arrow is the label.
			return Task.FromResult<ActionStateSnapshot?>(null);
		}

		var status = _client.Status;
		var set = SetOf(mode, parameters, status);
		if (set.Count == 0)
		{
			// Half-finished drafts arrive here too: nothing to report yet.
			return Task.FromResult<ActionStateSnapshot?>(null);
		}

		var states = StatesFor(set);
		if (status == null)
		{
			return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(states, "unavailable"));
		}

		var key = KeyOf(set);
		int active = IndexOf(set, status.ActiveLayout);
		if (active >= 0)
		{
			// Remember what's active, however it was applied (deck, tray, LandMark's window).
			_lastUsed.Remember(key, set[active]);
			return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(states, OnId(active)));
		}

		return Task.FromResult<ActionStateSnapshot?>(new ActionStateSnapshot(states, OffId(ReturnIndex(set, _lastUsed.Get(key)))));
	}

	// ───────────────────────────── States and labels ─────────────────────────────

	/// <summary>One green and one gray state per layout in the set, plus Unavailable.</summary>
	internal static IReadOnlyList<ActionStateDefinition> StatesFor(IReadOnlyList<string> set)
	{
		var states = new List<ActionStateDefinition>(set.Count * 2 + 1);
		for (int i = 0; i < set.Count; i++)
		{
			states.Add(new ActionStateDefinition(OnId(i), Strings.States.LayoutActive(layout: set[i]))
			{
				DefaultAppearance = StateStyles.Active(Label(set[i], i, set.Count, active: true)),
			});
		}

		for (int i = 0; i < set.Count; i++)
		{
			states.Add(new ActionStateDefinition(OffId(i), Strings.States.LayoutInactive(layout: set[i]))
			{
				DefaultAppearance = StateStyles.Inactive(Label(set[i], i, set.Count, active: false)),
			});
		}

		states.Add(new ActionStateDefinition("unavailable", MacroDeckStrings.States.Unavailable())
		{
			DefaultAppearance = StateStyles.Unavailable(),
		});
		return states;
	}

	private static string OnId(int index) => $"active-{index + 1}";

	private static string OffId(int index) => $"inactive-{index + 1}";

	/// <summary>
	/// The button's text: the layout's full name, and on the next line its position: dots up to 5
	/// (⚫ for the active one), otherwise "n of N" ("– of N" while none is active).
	/// </summary>
	internal static string Label(string layout, int index, int count, bool active)
	{
		string position = count <= MaxDots
			? string.Join(" ", Enumerable.Range(0, count).Select(i => active && i == index ? ActiveDot : OtherDot))
			: active ? $"{index + 1} of {count}" : $"– of {count}";
		return $"{layout}\n{position}";
	}

	// ───────────────────────────── Which layouts, and where a press goes ─────────────────────────────

	private static string ModeOf(IReadOnlyDictionary<string, object?> parameters) =>
		ActionHelpers.Text(parameters.GetValueOrDefault(ModeParameter)) ?? "toggle";

	/// <summary>
	/// The button's layouts in the order the dots show them: A then B for Toggle; for Cycle, the ticked
	/// layouts in LandMark's tab order (ticked layouts LandMark doesn't have are left out while it's running).
	/// </summary>
	internal static IReadOnlyList<string> SetOf(string mode, IReadOnlyDictionary<string, object?> parameters, LandMarkStatus? status)
	{
		if (mode == "toggle")
		{
			var a = ActionHelpers.Text(parameters.GetValueOrDefault(LayoutAParameter));
			var b = ActionHelpers.Text(parameters.GetValueOrDefault(LayoutBParameter));
			return a == null || b == null || string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? [] : [a, b];
		}

		var ticked = ActionHelpers.Names(parameters.GetValueOrDefault(LayoutsParameter));
		if (status == null || status.Layouts.Count == 0)
		{
			return ticked;
		}

		return [.. status.Layouts.Where(l => ticked.Contains(l, StringComparer.OrdinalIgnoreCase))];
	}

	/// <summary>Same key for the same layouts, whatever their case. Order matters (A/B, tab order).</summary>
	internal static string KeyOf(IReadOnlyList<string> set) =>
		string.Join("\n", set.Select(l => l.ToUpperInvariant()));

	private static int IndexOf(IReadOnlyList<string> set, string? layout) =>
		layout == null ? -1 : set.ToList().FindIndex(l => string.Equals(l, layout, StringComparison.OrdinalIgnoreCase));

	/// <summary>While none is active: the one used last, or the first if there's none (or it's gone).</summary>
	internal static int ReturnIndex(IReadOnlyList<string> set, string? lastUsed) =>
		Math.Max(0, IndexOf(set, lastUsed));

	/// <summary>
	/// Where a press goes: while one of the set is active, the next one (wrapping; for two, the other one);
	/// otherwise the one used last.
	/// </summary>
	internal static int TargetIndex(IReadOnlyList<string> set, string? activeLayout, string? lastUsed)
	{
		int active = IndexOf(set, activeLayout);
		return active >= 0 ? (active + 1) % set.Count : ReturnIndex(set, lastUsed);
	}

	/// <summary>Next / Previous through all layouts, wrapping. From a layout not in the list: first / last.</summary>
	internal static int StepIndex(IReadOnlyList<string> layouts, string? activeLayout, bool forward)
	{
		int active = IndexOf(layouts, activeLayout);
		if (active < 0) return forward ? 0 : layouts.Count - 1;
		return (active + (forward ? 1 : -1) + layouts.Count) % layouts.Count;
	}

	// ───────────────────────────── Pressing ─────────────────────────────

	private sealed class Executor(SwitchLayoutsAction action) : IActionExecutor
	{
		public async Task<ActionResult> ExecuteAsync(ActionExecutionContext context)
		{
			// Decide from LandMark's state right now, so the press does what the button shows.
			var status = await action._client.SendAsync(new LandMarkRequest { Command = "status" }, context.CancellationToken)
				.ConfigureAwait(false);
			if (status == null)
			{
				return ActionResult.Failed(ActionErrorCodes.NotConnected, Strings.Errors.NotRunning());
			}

			// Same shape as the state poll's parameters.
			IReadOnlyDictionary<string, object?> parameters = context.Parameters.ToDictionary(kv => kv.Key, kv => (object?)kv.Value);
			var mode = ModeOf(parameters);
			if (mode is "next" or "previous")
			{
				if (status.Layouts.Count < 2)
				{
					return ActionResult.Failed(ActionErrorCodes.Unavailable, Strings.Errors.NothingToSwitch());
				}

				var to = status.Layouts[StepIndex(status.Layouts, status.ActiveLayout, forward: mode == "next")];
				return await ApplyAsync(to, null, context.CancellationToken).ConfigureAwait(false);
			}

			if (mode == "toggle")
			{
				var a = ActionHelpers.Text(parameters.GetValueOrDefault(LayoutAParameter));
				var b = ActionHelpers.Text(parameters.GetValueOrDefault(LayoutBParameter));
				if (a == null || b == null || string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
				{
					return ActionResult.Failed(ActionErrorCodes.InvalidParameter, Strings.Errors.ChooseTwoLayouts());
				}

				foreach (var name in new[] { a, b })
				{
					if (!status.Layouts.Contains(name, StringComparer.OrdinalIgnoreCase))
					{
						return ActionResult.Failed(ActionErrorCodes.InvalidParameter, Strings.Errors.LayoutMissing(layout: name));
					}
				}
			}

			var set = SetOf(mode, parameters, status);
			if (set.Count < 2)
			{
				return ActionResult.Failed(ActionErrorCodes.InvalidParameter, Strings.Errors.TickTwoLayouts());
			}

			var key = KeyOf(set);
			int target = TargetIndex(set, status.ActiveLayout, action._lastUsed.Get(key));
			return await ApplyAsync(set[target], (key, target), context.CancellationToken).ConfigureAwait(false);

			async Task<ActionResult> ApplyAsync(string layout, (string Key, int Index)? remember, CancellationToken ct)
			{
				var response = await action._client.SendAsync(new LandMarkRequest { Command = "apply-layout", Layout = layout }, ct)
					.ConfigureAwait(false);
				if (response is { Ok: true } && remember is { } r)
				{
					action._lastUsed.Remember(r.Key, layout);
				}

				return ActionHelpers.ToResult(response, remember is { } s ? OnId(s.Index) : null);
			}
		}
	}
}
