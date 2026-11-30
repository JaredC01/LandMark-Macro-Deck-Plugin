using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

/// <summary>
/// The default look of every LandMark button state: green when the state is active (or pressing will do
/// something), gray when it's inactive, slate when LandMark isn't running. Every state sets a background
/// and a text color together, never one without the other, so buttons read the same in Macro Deck's light
/// and dark themes. Users can restyle any state; these only apply when a button first uses the states.
/// </summary>
internal static class StateStyles
{
	public static ActionStateAppearance Active(string? label = null) =>
		new() { BackgroundColor = "#22c55e", LabelColor = "#14532d", Label = label };

	public static ActionStateAppearance ActiveLight(string? label = null) =>
		new() { BackgroundColor = "#86efac", LabelColor = "#14532d", Label = label };

	/// <summary>Inactive (nothing to do, or not the active one): gray, white label, in both themes.</summary>
	public static ActionStateAppearance Inactive(string? label = null) =>
		new() { BackgroundColor = "#666666", LabelColor = "#ffffff", Label = label };

	/// <summary>Close clients at rest: light red, dark red label, so it isn't mistaken for a gray
	/// Show / Hide button; lighter than <see cref="Confirm"/> so the armed state still stands out.</summary>
	public static ActionStateAppearance Danger(string? label = null) =>
		new() { BackgroundColor = "#fca5a5", LabelColor = "#7f1d1d", Label = label };

	/// <summary>Waiting for a confirming second press (Close clients): red, white label.</summary>
	public static ActionStateAppearance Confirm(string? label = null) =>
		new() { BackgroundColor = "#ef4444", LabelColor = "#ffffff", Label = label };

	/// <summary>Something is under way (Close clients after confirming): amber, dark label.</summary>
	public static ActionStateAppearance Busy(string? label = null) =>
		new() { BackgroundColor = "#f59e0b", LabelColor = "#3b2300", Label = label };

	public static ActionStateAppearance Unavailable(string? label = null) =>
		new() { BackgroundColor = "#4a5568", LabelColor = "#cbd5e0", Label = label };

	/// <summary>
	/// Just a default label, no colors: for actions that have nothing to show (Reapply, Cycle stack), so a new
	/// button gets a label and keeps Macro Deck's normal look. The one exception to "both colors or none" is none.
	/// </summary>
	public static ActionStateAppearance Plain(string label) => new() { Label = label };
}
