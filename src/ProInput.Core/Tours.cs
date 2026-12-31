namespace ProInput;

/// <summary>One bubble of the guided tour. Its texts are "tour.{page}.{Id}.title" and ".text". Targets: the marks of the elements it can point at, the first one on screen wins;
/// none = a bubble in the middle. Optional: skipped when the first target is not on screen (settings of the advanced mode).</summary>
/// <param name="Since">0 = there from the beginning; above, the round of new bubbles it came with (see <see cref="Tours.Pending"/>).</param>
public sealed record TourStep(int Id, string[] Targets, bool Optional = false, int Since = 0);

/// <summary>The guided tour: one per page, shown the first time the page is opened. The texts are in Strings.</summary>
public static class Tours
{
    static TourStep S(int id, params string[] targets) => new(id, targets);
    static TourStep Adv(int id, string target) => new(id, [target], true);
    static TourStep New(int since, TourStep s) => s with { Since = since };

    public static readonly IReadOnlyDictionary<string, TourStep[]> All = new Dictionary<string, TourStep[]>
    {
        ["home"] = [S(1), S(2, "dash.source"), S(3, "dash.main"), S(4, "dash.engine"), S(5, "dash.calibration"), S(6, "dash.profile"), S(7, "nav"), S(8, "dash.tour")],
        ["tuning"] = [New(1, S(15, "tune.guide")), S(1, "tune.view"), S(2, "tune.graph"), S(3, "tune.link"), S(4, "tune.bits"), S(5, "tune.shapes"), S(6, "tune.dead"), S(7, "tune.anti"), Adv(8, "tune.curve"), Adv(9, "tune.outer"), Adv(10, "tune.gains"),
            S(11, "tune.triggers"), S(12, "tune.rate"), S(13, "tune.advanced"), S(14)],
        ["calibration"] = [S(1), S(2, "cal.choice"), S(3, "cal.start", "cal.card"), S(4, "cal.fixes", "cal.card"), S(5, "cal.center", "cal.card"), S(6, "cal.asym"), New(1, Adv(7, "cal.filters"))],
        ["profiles"] = [S(1, "prof.builtin"), S(2, "prof.save"), New(1, S(3, "prof.mine")), S(4, "prof.undo", "prof.mine"), New(1, S(5, "prof.switch")), New(1, S(6, "prof.game"))],
        ["measure"] = [New(1, S(1, "test.tabs")), New(1, S(2, "test.start")), New(1, S(3, "test.save"))],
        ["remap"] = [S(1, "remap.enable"), S(2, "remap.ask")],
        ["overlay"] = [S(1, "overlay.enable")],
        ["diag"] = [S(1, "diag.check"), S(2, "diag.restore"), S(3, "diag.recovery"), New(1, S(5, "diag.health")), S(4, "diag.report")],
        ["settings"] = [S(1, "set.text"), S(2, "set.colors"), S(3, "set.updates"), S(4, "set.hide"), S(5, "set.autostart"), S(6, "set.startup"), S(7, "set.pad"), S(8, "set.extras")],
    };

    public static string Key(string page, int id, string part) => $"tour.{page}.{id}.{part}";

    /// <summary>The bubbles still to show on this page: all of them the first time, then only those added since, once. Empty = nothing.</summary>
    public static TourStep[] Pending(string seen, string page) => !All.TryGetValue(page, out var steps) ? [] : !Seen(seen, page) ? steps : steps.Any(s => s.Since > 0) && !Seen(seen, Round(page)) ? [.. steps.Where(s => s.Since > Latest(seen, page))] : [];
    static string Round(string page) => page + "@" + All[page].Max(s => s.Since);
    static int Latest(string seen, string page) => List(seen).Where(k => k.StartsWith(page + "@", StringComparison.Ordinal)).Select(k => int.TryParse(k.AsSpan(page.Length + 1), out int n) ? n : 0).DefaultIfEmpty().Max();

    // which tours were shown, as kept in the settings: "home,tuning,tuning@1" (@ = the latest round of new bubbles shown there)
    static string[] List(string seen) => seen.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public static bool Seen(string seen, string page) => List(seen).Contains(page);
    public static string Add(string seen, string page) => string.Join(',', List(seen).Append(page).Concat(All.TryGetValue(page, out var s) && s.Any(x => x.Since > 0) ? [Round(page)] : []).Distinct());
    public static bool AllSeen(string seen) => All.Keys.All(k => Seen(seen, k));
}

/// <summary>Where the bubble goes: beside what it explains, never outside the window.</summary>
public static class TourLayout
{
    public const double Gap = 14, Edge = 12;

    /// <summary>Top-left corner of a bubble of size (bw, bh) in a window of size (w, h). Target = (left, top, right, bottom); null = middle of the window.
    /// Below, above, to the right, to the left: the first side with enough room; when there is none, the bottom of the window, over the target.</summary>
    public static (double X, double Y, bool Covers) Place(double w, double h, (double L, double T, double R, double B)? target, double bw, double bh)
    {
        double maxX = Math.Max(Edge, w - bw - Edge), maxY = Math.Max(Edge, h - bh - Edge);
        if (target is not { } t) return (Math.Max(Edge, (w - bw) / 2), Math.Max(Edge, (h - bh) / 2), false);
        double cx = Math.Clamp((t.L + t.R - bw) / 2, Edge, maxX), cy = Math.Clamp((t.T + t.B - bh) / 2, Edge, maxY);
        if (t.B + Gap + bh + Edge <= h) return (cx, t.B + Gap, false);
        if (t.T - Gap - bh >= Edge) return (cx, t.T - Gap - bh, false);
        if (t.R + Gap + bw + Edge <= w) return (t.R + Gap, cy, false);
        if (t.L - Gap - bw >= Edge) return (t.L - Gap - bw, cy, false);
        return (cx, maxY, true);
    }
}
