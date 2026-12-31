namespace ProInput;

/// <summary>The names of the pads and the latest results, shared by the parts of the Test tab. The name counts: two pads often say they are the same "XInput Controller".</summary>
internal static class TestDesk
{
    public static TestBook Book { get; private set; } = new();

    public static void Load() { try { if (File.Exists(AppPaths.TestsFile)) Book = Json.Deserialize<TestBook>(File.ReadAllText(AppPaths.TestsFile)) ?? new(); } catch (Exception e) { Log.Handled("Reading the test results", e); } }
    public static void Save() { try { AtomicFile.WriteAllText(AppPaths.TestsFile, Json.Serialize(Book)); } catch (Exception e) { Log.Handled("Saving the test results", e); } }

    public static string Key(Session s) => s.CalPad?.Key ?? "";
    public static string Name(Session s) => Book.Names.TryGetValue(Key(s), out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : s.CalPad is { } p ? string.IsNullOrWhiteSpace(p.Name) ? p.Model : p.Name : "?";
    public static string Pad(Session s) => TestBook.PadOf(Key(s), Name(s));
    public static void Rename(Session s, string name) => Book.Names[Key(s)] = name;
}
