using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Snapario.Core;

namespace Snapario;

/// <summary>
/// Runs the network that paints over what is erased in a photo: LaMa by Samsung Research, on this PC
/// only. It is `Assets/Erase.onnx`, made from the published one by `Tools/make-erase-model.py`. The agent server is built from this file too.
/// </summary>
static class ErasePainter
{
    /// <summary>Told when it painted, and why when it could not: the fallback looks like it worked.</summary>
    public static Action<string>? Note { get; set; }
    static readonly object gate = new();
    static InferenceSession? model;
    // What it painted last. Each part that is hidden draws all the others again, and those are the same.
    static readonly List<(string Key, float[] Picture)> painted = [];
    // The network takes much memory: it is let go a minute after it was last used.
    static readonly Timer rest = new(_ => { lock (gate) { model?.Dispose(); model = null; } });

    /// <summary>
    /// Null when it cannot be run, and then the part is filled with pieces of the photo. It takes a
    /// while: call it off the UI thread.
    /// </summary>
    public static float[]? Paint(float[] input)
    {
        var key = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(input.AsSpan())));
        lock (gate)
        {
            if (painted.FirstOrDefault(p => p.Key == key).Picture is { } known) return known;
            try
            {
                model ??= new InferenceSession(Path.Combine(AppContext.BaseDirectory, "Assets", "Erase.onnx"));
                using var x = OrtValue.CreateTensorValueFromMemory(input, [1, 4, PhotoFill.Side, PhotoFill.Side]);
                using var options = new RunOptions();
                using var made = model.Run(options, ["x"], [x], ["y"]);
                var picture = made[0].GetTensorDataAsSpan<float>().ToArray();
                painted.Add((key, picture));
                if (painted.Count > 8) painted.RemoveAt(0);
                Note?.Invoke("[erase] The network painted");
                return picture;
            }
            // Without it, such as with its libraries missing, the photo is filled from pieces.
            catch (Exception e)
            {
                Note?.Invoke($"[erase] The network could not run: {e.GetBaseException().Message}");
                return null;
            }
            finally { rest.Change(TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan); }
        }
    }
}
