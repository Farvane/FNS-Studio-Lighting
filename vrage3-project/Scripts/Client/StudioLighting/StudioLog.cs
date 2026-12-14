// FNS Studio Lighting (vanilla mod): logging. Lines carry the kit app's prefix "[FNS Studio Lighting] ". Problems are
// always written; step-by-step detail only with debug logging on.
#nullable enable
using System;
using Fns.ModUi;

namespace Farvane.StudioLighting.Mod;

/// <summary>Mod logging through the kit host.</summary>
internal sealed class StudioLog
{
    // KN023: the one piece of state lives in this singleton.
    private static readonly StudioLog Instance = new StudioLog();

    private bool _debug;

    private StudioLog()
    {
    }

    internal static bool DebugEnabled
    {
        get => Instance._debug;
        set => Instance._debug = value;
    }

    internal static void Info(string message) => FnsUi.Session.Log(message);

    internal static void Debug(string message)
    {
        if (DebugEnabled)
            FnsUi.Session.Log("[debug] " + message);
    }

    /// <summary>The text a screen or toast shows for a failed action.</summary>
    internal static string Describe(Exception error) =>
        error is InvalidOperationException || error is ArgumentException || error is FormatException
            ? error.Message
            : "Failed (" + error.GetType().Name + "). Check the SE2 log.";
}
