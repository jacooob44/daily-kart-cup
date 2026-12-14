using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace DailyKartCup.Web.Components;

/// <summary>
/// The fast lane between game.js and C#.
///
/// Blazor's usual [JSInvokable] calls turn the arguments and the answer into JSON text and
/// parse them again on the other side. [JSExport] (from .NET 7) skips that: numbers and
/// bools are passed directly, and a double[] arrives in JavaScript as a normal array.
/// game.js calls <see cref="Tick"/> once per frame, so this saves work on every frame.
///
/// [JSExport] only works on static methods, so this forwards to the game screen that is open.
/// </summary>
public static partial class GameInterop
{
    internal static GameScreen? Current;

    static readonly double[] Empty = [];

    [JSExport]
    [SupportedOSPlatform("browser")]
    [return: JSMarshalAs<JSType.Array<JSType.Number>>]
    public static double[] Tick(double dt, double throttle, double steer, bool drift, bool restart, bool toggleGhosts) =>
        Current?.Tick(dt, (float)throttle, (float)steer, drift, restart, toggleGhosts) ?? Empty;
}
