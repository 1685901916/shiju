using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Windows;
using SelectionAssistant.Core;

namespace SelectionAssistant.Windows;

// The local 生词本 plus its OSS sync. Saving is local first and never waits for the network; a sync pass runs
// shortly after each change, at startup, when the 生词本 page opens and on demand.
public sealed class VocabularyService : Observable
{
    private readonly string path, devicePath;
    private readonly Func<OssSettings?> oss;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly System.Windows.Threading.DispatcherTimer soon = new() { Interval = TimeSpan.FromSeconds(2) };
    private VocabularyBook book;
    private Task? running;
    private bool again;
    private string status = "";
    public string? LoadError { get; }
    public event Action? Changed;

    public VocabularyService(string dataDirectory, Func<OssSettings?> oss)
    {
        path = Path.Combine(dataDirectory, "vocabulary.json");
        devicePath = Path.Combine(dataDirectory, "vocabulary-device.txt");
        this.oss = oss;
        try { book = VocabularyBook.Load(path); }
        catch (Exception) { book = new(); LoadError = "生词本文件无法读取，已保留原文件，暂不保存新单词。"; }
        soon.Tick += (_, _) => { soon.Stop(); _ = SyncAsync(); };
        Status = Configured ? "尚未同步" : "未开启云同步，生词保存在本机";
    }

    public string Status { get => status; private set { status = value; Notify(); } }
    public int Count => book.Words.Count;
    public bool Configured => oss()?.Complete == true;
    public bool Contains(string word) => book.Contains(word);
    public IEnumerable<JsonObject> Words => book.Words.Select(w => w.Value).OfType<JsonObject>()
        .OrderByDescending(w => w["updatedAt"] is JsonValue v && v.TryGetValue<long>(out var t) ? t : 0);

    public void Save(string word, JsonObject? entry, string sentence, string title)
    {
        if (LoadError is not null) { Status = LoadError; return; }
        book.Save(word, entry, sentence, title, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Commit();
    }

    public void Remove(string word)
    {
        if (LoadError is not null) { Status = LoadError; return; }
        book.Remove(word, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Commit();
    }

    private void Commit()
    {
        try { book.SaveTo(path); }
        catch (Exception) { Status = "生词本保存失败，请检查磁盘空间与数据目录权限。"; }
        Notify(nameof(Count));
        Changed?.Invoke();
        if (Configured) { soon.Stop(); soon.Start(); }
    }

    // Runs on the UI thread; network I/O awaits without blocking it, and the merge happens back here, so a word
    // saved while a pass is downloading is part of the merge (or of the next pass).
    public Task SyncAsync()
    {
        if (running is not null) { again = true; return running; }
        return running = Loop();
        async Task Loop()
        {
            try { do { again = false; await SyncOnce(); } while (again); }
            finally { running = null; }
        }
    }

    public async Task<string> TestAsync(OssSettings settings)
    {
        var keys = await new OssClient(http, settings).List(VocabularySync.Prefix);
        return $"连接成功，云端有 {keys.Count(k => k.EndsWith(".json", StringComparison.Ordinal))} 台设备的生词。";
    }

    private async Task SyncOnce()
    {
        var settings = oss();
        if (settings?.Complete != true) { Status = "未开启云同步，生词保存在本机"; return; }
        if (LoadError is not null) { Status = LoadError; return; }
        Status = "正在同步生词…";
        try
        {
            var client = new OssClient(http, settings);
            var remote = await VocabularySync.Fetch(client);
            var deviceId = DeviceId();
            var output = VocabularySync.Apply(book, deviceId, remote);
            book.SaveTo(path);
            Notify(nameof(Count));
            Changed?.Invoke();
            await client.Write(VocabularySync.DeviceKey(deviceId), output);
            Status = $"已同步 · {DateTime.Now:HH:mm} · 与 PiliPlus / PiliTube 共用";
        }
        catch (Exception ex)
        {
            Status = "同步失败：" + (ex is HttpRequestException { StatusCode: not null } or InvalidDataException or ArgumentException ? ex.Message : "请检查网络和 OSS 设置。") + "生词已保存在本机。";
        }
    }

    // Kept outside settings so copying settings to another PC never clones this device's cloud file.
    private string DeviceId()
    {
        if (File.Exists(devicePath) && File.ReadAllText(devicePath).Trim() is var existing && System.Text.RegularExpressions.Regex.IsMatch(existing, "^[0-9a-f]{32}$"))
            return existing;
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        File.WriteAllText(devicePath, id);
        return id;
    }
}
