using Microsoft.JSInterop;

namespace DailyKartCup.Web.Game;

/// <summary>
/// Everything the game remembers in this browser (localStorage). Keeping every key in
/// one class means no magic strings scattered around the code.
/// </summary>
public sealed class LocalStore(IJSRuntime js)
{
    const string Prefix = "dkc.";

    // In Blazor WebAssembly the JS runtime can be called synchronously, which keeps
    // these simple properties instead of async methods everywhere.
    readonly IJSInProcessRuntime js = (IJSInProcessRuntime)js;

    string Get(string key) => js.Invoke<string?>("localStorage.getItem", Prefix + key) ?? "";
    void Set(string key, string value) => js.InvokeVoid("localStorage.setItem", Prefix + key, value);
    void Remove(string key) => js.InvokeVoid("localStorage.removeItem", Prefix + key);

    // --- Player identity (from the server) ---

    public string Token { get => Get("token"); set => Set("token", value); }
    public string PlayerName { get => Get("name"); set => Set("name", value); }
    public bool IsRegistered => Token.Length > 0;

    /// <summary>True once the player chose "play offline", so we stop asking for a name.</summary>
    public bool ChoseOffline { get => Get("offline") == "1"; set => Set("offline", value ? "1" : "0"); }

    public bool ShowGhosts { get => Get("ghosts") != "0"; set => Set("ghosts", value ? "1" : "0"); }

    // --- Personal best for a day ---

    public bool TryGetBest(string dateKey, out int frames, out int[] splits, out string ghostBase64)
    {
        int.TryParse(Get($"best.{dateKey}.frames"), out frames);
        ghostBase64 = Get($"best.{dateKey}.ghost");
        splits = Get($"best.{dateKey}.splits")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(int.Parse).ToArray();
        return frames > 0;
    }

    public void SaveBest(string dateKey, int frames, int[] splits, string ghostBase64)
    {
        Set($"best.{dateKey}.frames", frames.ToString());
        Set($"best.{dateKey}.splits", string.Join(",", splits));
        Set($"best.{dateKey}.ghost", ghostBase64);
        Set("lastBestDay", dateKey);
    }

    /// <summary>Fastest time through each sector today (any lap), in frames.</summary>
    public int[] GetBestSectors(string dateKey, int count)
    {
        var sectors = Get($"best.{dateKey}.sectors")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(int.Parse).ToArray();
        return sectors.Length == count ? sectors : [];
    }

    public void SaveBestSectors(string dateKey, int[] sectors) =>
        Set($"best.{dateKey}.sectors", string.Join(",", sectors));

    /// <summary>Remove an older day's ghost so storage doesn't grow forever (browsers limit it).</summary>
    public void ForgetOtherDays(string todayKey)
    {
        string last = Get("lastBestDay");
        if (last.Length == 0 || last == todayKey) return;
        Remove($"best.{last}.ghost");
        Remove($"best.{last}.splits");
        Remove($"best.{last}.frames");
        Remove($"best.{last}.sectors");
    }
}
