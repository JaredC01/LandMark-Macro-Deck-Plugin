using System.Collections;
using System.Text.Json;
using MacroDeck.Sdk.Actions;

namespace LandMark.MacroDeck.Actions;

internal static class ActionHelpers
{
	/// <summary>A configured parameter as trimmed text, or null when it's missing or blank.</summary>
	public static string? Text(object? value) =>
		value?.ToString() is { } text && text.Trim().Length > 0 ? text.Trim() : null;

	/// <summary>A checkbox parameter's value, whichever shape Macro Deck sends it in (bool, JSON or text). Missing is false.</summary>
	public static bool Flag(object? value) => value switch
	{
		bool b => b,
		JsonElement { ValueKind: JsonValueKind.True } => true,
		JsonElement { ValueKind: JsonValueKind.String } s => bool.TryParse(s.GetString(), out var parsed) && parsed,
		string text => bool.TryParse(text.Trim(), out var parsed) && parsed,
		_ => false,
	};

	/// <summary>Turns LandMark's answer into an honest action result.</summary>
	public static ActionResult ToResult(LandMarkStatus? response, string? expectedStateId = null)
	{
		if (response == null)
		{
			return ActionResult.Failed(ActionErrorCodes.NotConnected, Strings.Errors.NotRunning());
		}

		if (!response.Ok)
		{
			return ActionResult.Failed(ActionErrorCodes.ProviderRejected, Strings.Errors.LandMarkSaid(message: response.Message));
		}

		return expectedStateId == null ? ActionResult.Success() : ActionResult.Success(expectedStateId);
	}

	/// <summary>
	/// The ticked names (characters or layouts) from a multi-select parameter value, whichever shape Macro Deck sends it in: a JSON array,
	/// a list, or text (a JSON array, or names separated by commas or new lines).
	/// </summary>
	internal static IReadOnlyList<string> Names(object? value)
	{
		IEnumerable<string?> raw = value switch
		{
			null => [],
			string text => FromText(text),
			JsonElement { ValueKind: JsonValueKind.Array } array =>
				array.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString()),
			JsonElement { ValueKind: JsonValueKind.String } text => FromText(text.GetString() ?? ""),
			JsonElement => [],
			IEnumerable list => list.Cast<object?>().Select(o => o?.ToString()),
			_ => [value.ToString()],
		};

		return [.. raw
			.Select(n => n?.Trim() ?? "")
			.Where(n => n.Length > 0)
			.Distinct(StringComparer.OrdinalIgnoreCase)];

		static IEnumerable<string?> FromText(string text)
		{
			text = text.Trim();
			if (text.StartsWith('['))
			{
				try
				{
					return JsonSerializer.Deserialize<List<string?>>(text) ?? [];
				}
				catch (JsonException)
				{
					// Not JSON after all: fall through to splitting.
				}
			}

			// EVE character names can't contain commas.
			return text.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
		}
	}
}
