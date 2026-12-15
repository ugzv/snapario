namespace Snapario.Core;

/// <summary>
/// A language model that runs on this PC. The Mac app uses Apple's on-device model; the Windows
/// app fills <see cref="Namer.Model"/> with the Windows AI APIs. Nothing is sent anywhere.
/// </summary>
public interface ILanguageModel
{
    /// <summary>True when the model can answer now.</summary>
    bool IsReady { get; }

    /// <summary>
    /// What the model answers to the prompt, given the instructions, or null when it could not.
    /// The caller asks for a JSON answer and checks it.
    /// </summary>
    Task<string?> Respond(string instructions, string prompt);
}

/// <summary>The icon of an app, for the strip under a framed picture. The Windows app fills <see cref="CaptureStrip.SourceIcon.Apps"/>.</summary>
public interface IAppIcons
{
    /// <summary>The icon of the app with this identifier, or null when it is not known here.</summary>
    PixelImage? Icon(string appId);
}
