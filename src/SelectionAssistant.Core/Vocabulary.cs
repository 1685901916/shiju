using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SelectionAssistant.Core;

// Offline ECDICT (MIT) in the same 128-shard layout as PiliPlus: a shard maps a lowercase headword to an entry,
// or an inflection to the headword it belongs to. Shard index = sum((i + 1) * UTF-16 unit) % 128.
public static class EcDictionary
{
    private static readonly object gate = new();
    private static readonly LinkedList<(int Index, JsonDocument Shard)> recent = new();
    public static readonly Regex Word = new(@"[A-Za-z]+(?:['’-][A-Za-z]+)*", RegexOptions.Compiled);

    public static int Bucket(string key)
    {
        var hash = 0;
        for (int i = 0; i < key.Length; i++) hash = (hash + (i + 1) * key[i]) % 128;
        return hash;
    }

    public static string Normalize(string word) => word.Trim().ToLowerInvariant().Replace('’', '\'');

    public static JsonObject? Lookup(string word)
    {
        var key = Normalize(word);
        var visited = new HashSet<string>();
        for (int hop = 0; hop < 4 && visited.Add(key); hop++)
        {
            lock (gate)
            {
                if (!Shard(Bucket(key)).RootElement.TryGetProperty(key, out var value)) return null;
                if (value.ValueKind == JsonValueKind.String) { key = value.GetString()!; continue; }
                return value.ValueKind == JsonValueKind.Object ? JsonNode.Parse(value.GetRawText())!.AsObject() : null;
            }
        }
        return null;
    }

    // Like PiliPlus: an inflected form also carries its base word's entry as "baseEntry".
    public static JsonObject? LookupForStudy(string word)
    {
        var entry = Lookup(word);
        if (entry is null) return null;
        var lemma = Lemma(entry["exchange"]?.GetValue<string>() ?? "");
        if (lemma is null || lemma == entry["word"]?.GetValue<string>()) return entry;
        if (Lookup(lemma) is { } base_) entry["baseEntry"] = base_;
        return entry;
    }

    public static string? Lemma(string exchange)
    {
        foreach (var item in exchange.Split('/'))
            if (item.StartsWith("0:", StringComparison.Ordinal) && Regex.IsMatch(item[2..].Trim(), @"^[a-zA-Z]+(?:['-][a-zA-Z]+)*$"))
                return item[2..].Trim().ToLowerInvariant();
        return null;
    }

    public static string Forms(string exchange)
    {
        var names = new Dictionary<string, string> { ["p"] = "过去式", ["d"] = "过去分词", ["i"] = "现在分词", ["3"] = "第三人称单数", ["s"] = "复数", ["r"] = "比较级", ["t"] = "最高级" };
        return string.Join("  ·  ", exchange.Split('/').Select(part => part.Split(':', 2)).Where(p => p.Length == 2 && p[1].Length > 0 && names.ContainsKey(p[0])).Select(p => $"{names[p[0]]} {p[1]}"));
    }

    // Each decoded shard is a few MB; keep only the last few.
    private static JsonDocument Shard(int index)
    {
        for (var node = recent.First; node is not null; node = node.Next)
            if (node.Value.Index == index) { recent.Remove(node); recent.AddFirst(node); return node.Value.Shard; }
        using var stream = typeof(EcDictionary).Assembly.GetManifestResourceStream($"dict/{index}.json.gz") ?? throw new InvalidDataException("词典数据缺失。");
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var shard = JsonDocument.Parse(gzip);
        recent.AddFirst((index, shard));
        if (recent.Count > 6) { recent.Last!.Value.Shard.Dispose(); recent.RemoveLast(); }
        return shard;
    }
}

// The shared 生词本: the same record and snapshot format as PiliPlus 学习版 and PiliTube, so one OSS prefix
// serves every app. Records are kept as JSON nodes so fields written by other apps survive a round trip.
public sealed class VocabularyBook
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public JsonObject Words { get; private set; } = new();
    public JsonObject Deleted { get; private set; } = new();

    public static string Key(string word) => word.Trim().ToLowerInvariant();
    public bool Contains(string word) => Words.ContainsKey(Key(word));
    public JsonObject? Get(string word) => Words[Key(word)] as JsonObject;

    // Saving again from another sentence keeps every earlier context, as PiliPlus does.
    public void Save(string word, JsonObject? entry, string sentence, string title, long now)
    {
        var key = Key(word);
        var contexts = new JsonArray();
        if (Words[key] is JsonObject previous)
        {
            if (previous["contexts"] is JsonArray old) foreach (var context in old) contexts.Add(context?.DeepClone());
            else contexts.Add(new JsonObject { ["sentence"] = previous["sentence"]?.DeepClone(), ["video"] = previous["video"]?.DeepClone(), ["timeMs"] = previous["timeMs"]?.DeepClone() });
        }
        if (!contexts.OfType<JsonObject>().Any(c => (c["video"]?.ToString() ?? "") == "" && c["sentence"]?.ToString() == sentence))
            contexts.Add(new JsonObject { ["sentence"] = sentence, ["video"] = "", ["timeMs"] = 0, ["title"] = title });
        Words[key] = new JsonObject
        {
            ["word"] = word.Trim(), ["entry"] = entry?.DeepClone(), ["sentence"] = sentence, ["video"] = "", ["timeMs"] = 0,
            ["updatedAt"] = now, ["contexts"] = contexts,
        };
    }

    public void Remove(string word, long now)
    {
        Words.Remove(Key(word));
        Deleted[Key(word)] = now;
    }

    public void Replace(JsonObject words, JsonObject deleted) { Words = words; Deleted = deleted; }

    public JsonObject Snapshot(string deviceId) => new() { ["schema"] = 1, ["deviceId"] = deviceId, ["words"] = Words.DeepClone(), ["deleted"] = Deleted.DeepClone() };

    public static VocabularyBook Load(string path)
    {
        var book = new VocabularyBook();
        if (!File.Exists(path)) return book;
        var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException("生词本文件无法读取。");
        book.Words = root["words"]?.DeepClone() as JsonObject ?? new();
        book.Deleted = root["deleted"]?.DeepClone() as JsonObject ?? new();
        return book;
    }

    public void SaveTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, new JsonObject { ["schema"] = 1, ["words"] = Words.DeepClone(), ["deleted"] = Deleted.DeepClone() }.ToJsonString(Json));
        File.Move(temp, path, true);
    }
}

// A port of PiliPlus's mergeVocabularySnapshots: per word the newest updatedAt wins (ties go to the larger device
// ID), a deletion beats any older save, and contexts from every device are pooled without duplicates.
public static class VocabularyMerge
{
    public static (JsonObject Words, JsonObject Deleted) Merge(IEnumerable<JsonObject> snapshots)
    {
        var words = new Dictionary<string, JsonObject>();
        var winners = new Dictionary<string, string>();
        var deleted = new Dictionary<string, long>();
        var candidates = new Dictionary<string, List<JsonObject>>();
        foreach (var snapshot in snapshots)
        {
            var device = snapshot["deviceId"]?.ToString() ?? "";
            if (snapshot["words"] is JsonObject source)
                foreach (var (key, node) in source)
                {
                    if (node is not JsonObject value) continue;
                    (candidates.TryGetValue(key, out var list) ? list : candidates[key] = new()).Add(value);
                    var time = Time(value["updatedAt"]);
                    if (!words.TryGetValue(key, out var previous) || time > Time(previous["updatedAt"]) ||
                        (time == Time(previous["updatedAt"]) && string.CompareOrdinal(device, winners.GetValueOrDefault(key, "")) > 0))
                    {
                        words[key] = value;
                        winners[key] = device;
                    }
                }
            if (snapshot["deleted"] is JsonObject removals)
                foreach (var (key, node) in removals)
                    if (Time(node) > deleted.GetValueOrDefault(key, 0)) deleted[key] = Time(node);
        }
        var merged = new JsonObject();
        foreach (var (key, winner) in words)
        {
            if (deleted.GetValueOrDefault(key, -1) >= Time(winner["updatedAt"])) continue;
            var record = winner.DeepClone().AsObject();
            var contexts = new JsonArray();
            var seen = new HashSet<string>();
            foreach (var candidate in candidates[key])
            {
                if (Time(candidate["updatedAt"]) <= deleted.GetValueOrDefault(key, -1)) continue;
                var source = candidate["contexts"] is JsonArray list ? list.OfType<JsonObject>()
                    : new[] { new JsonObject { ["sentence"] = candidate["sentence"]?.DeepClone(), ["video"] = candidate["video"]?.DeepClone(), ["timeMs"] = candidate["timeMs"]?.DeepClone() } };
                foreach (var context in source)
                {
                    if (context["sentence"]?.GetValueKind() != JsonValueKind.String || context["video"]?.GetValueKind() != JsonValueKind.String || context["timeMs"]?.GetValueKind() != JsonValueKind.Number) continue;
                    if (seen.Add(new JsonArray(context["video"]!.DeepClone(), context["timeMs"]!.DeepClone(), context["sentence"]!.DeepClone()).ToJsonString())) contexts.Add(context.DeepClone());
                }
            }
            record["contexts"] = contexts;
            merged[key] = record;
        }
        var removed = new JsonObject();
        foreach (var (key, time) in deleted) removed[key] = time;
        return (merged, removed);
    }

    private static long Time(JsonNode? node) => node is JsonValue value
        ? value.TryGetValue<long>(out var whole) ? whole : value.TryGetValue<int>(out var small) ? small : value.TryGetValue<double>(out var real) ? (long)real : 0
        : 0;
}

public sealed record OssSettings(string Endpoint, string Region, string Bucket, string AccessKeyId, string AccessKeySecret)
{
    public bool Complete => new[] { Endpoint, Region, Bucket, AccessKeyId, AccessKeySecret }.All(v => !string.IsNullOrWhiteSpace(v));
}

// The small S3 subset the snapshots need, against Aliyun OSS's S3-compatible API (virtual-hosted, SigV4),
// mirroring PiliPlus's StudyOssClient.
public sealed class OssClient
{
    private readonly HttpClient http;
    private readonly OssSettings settings;
    private readonly string endpoint;

    public OssClient(HttpClient http, OssSettings settings)
    {
        this.http = http;
        this.settings = settings;
        endpoint = Regex.Replace(settings.Endpoint.Trim(), "^https://", "");
        var host = new Regex(@"^[a-z0-9][a-z0-9.-]*[a-z0-9]$");
        if (!host.IsMatch(endpoint) || !host.IsMatch(settings.Bucket.Trim()) || !Regex.IsMatch(settings.Region.Trim(), "^[a-z0-9-]+$") || !settings.Complete)
            throw new ArgumentException("OSS 配置不完整或地址格式错误。");
    }

    private string Host => $"{settings.Bucket.Trim()}.{endpoint}";

    public async Task<List<string>> List(string prefix, CancellationToken token = default)
    {
        var keys = new List<string>();
        string? continuation = null;
        do
        {
            var query = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["list-type"] = "2", ["prefix"] = prefix };
            if (continuation is not null) query["continuation-token"] = continuation;
            var xml = XDocument.Parse(Encoding.UTF8.GetString(await Send(HttpMethod.Get, "", query, Array.Empty<byte>(), token)));
            keys.AddRange(xml.Descendants().Where(e => e.Name.LocalName == "Key").Select(e => e.Value).Where(k => k.StartsWith(prefix, StringComparison.Ordinal)));
            var truncated = xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "IsTruncated")?.Value == "true";
            continuation = truncated ? xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "NextContinuationToken")?.Value ?? throw new InvalidDataException("OSS 分页响应缺少续传标记。") : null;
        } while (continuation is not null);
        return keys;
    }

    public Task<byte[]> Read(string key, CancellationToken token = default) => Send(HttpMethod.Get, key, new SortedDictionary<string, string>(), Array.Empty<byte>(), token);
    public Task Write(string key, byte[] data, CancellationToken token = default) => Send(HttpMethod.Put, key, new SortedDictionary<string, string>(), data, token);

    public static string Authorization(string method, string path, string query, string host, string region, string accessKeyId, string accessKeySecret, DateTime time, byte[] body)
    {
        var stamp = time.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var date = stamp[..8];
        var payloadHash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonical = $"{method}\n{path}\n{query}\nhost:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{stamp}\n\n{signedHeaders}\n{payloadHash}";
        var scope = $"{date}/{region}/s3/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{stamp}\n{scope}\n{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant()}";
        static byte[] Sign(byte[] key, string value) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value));
        var signingKey = Sign(Sign(Sign(Sign(Encoding.UTF8.GetBytes("AWS4" + accessKeySecret), date), region), "s3"), "aws4_request");
        var signature = Convert.ToHexString(Sign(signingKey, toSign)).ToLowerInvariant();
        return $"AWS4-HMAC-SHA256 Credential={accessKeyId}/{scope},SignedHeaders={signedHeaders},Signature={signature}";
    }

    private async Task<byte[]> Send(HttpMethod method, string key, SortedDictionary<string, string> query, byte[] body, CancellationToken token)
    {
        var path = key.Length == 0 ? "/" : "/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
        var queryString = string.Join('&', query.Select(q => $"{Uri.EscapeDataString(q.Key)}={Uri.EscapeDataString(q.Value)}"));
        var now = DateTime.UtcNow;
        using var request = new HttpRequestMessage(method, $"https://{Host}{path}{(queryString.Length == 0 ? "" : "?" + queryString)}");
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant());
        request.Headers.TryAddWithoutValidation("x-amz-date", now.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("x-oss-s3-compat", "true");
        request.Headers.TryAddWithoutValidation("Authorization", Authorization(method.Method, path, queryString, Host, settings.Region.Trim(), settings.AccessKeyId.Trim(), settings.AccessKeySecret.Trim(), now, body));
        if (method == HttpMethod.Put) request.Content = new ByteArrayContent(body);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException((int)response.StatusCode switch { 403 => "OSS 拒绝访问，请检查 AccessKey 和存储桶", 404 => "找不到存储桶，请检查 Bucket 和 Endpoint", _ => "OSS 暂时不可用" } + $"（HTTP {(int)response.StatusCode}）。", null, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }
}

// One sync pass, as PiliPlus does it: read every device's snapshot under the shared prefix, merge with the local
// book, keep the result locally and upload this device's own file. Nobody ever rewrites another device's file.
public static class VocabularySync
{
    public const string Prefix = "piliplus/english-study/vocabulary-v1/";
    private static readonly Regex DeviceFile = new(@"^device-[0-9a-f]{32}\.json$");

    public static async Task<List<JsonObject>> Fetch(OssClient client, CancellationToken token = default)
    {
        var snapshots = new List<JsonObject>();
        foreach (var key in await client.List(Prefix, token))
        {
            if (!DeviceFile.IsMatch(key[Prefix.Length..])) continue;
            if (JsonNode.Parse(await client.Read(key, token)) is not JsonObject snapshot || snapshot["schema"]?.ToString() != "1")
                throw new InvalidDataException("云端生词文件格式无效。");
            snapshots.Add(snapshot);
        }
        return snapshots;
    }

    public static byte[] Apply(VocabularyBook book, string deviceId, IEnumerable<JsonObject> remote)
    {
        var (words, deleted) = VocabularyMerge.Merge(remote.Prepend(book.Snapshot(deviceId)));
        book.Replace(words, deleted);
        var output = book.Snapshot(deviceId);
        output["updatedAt"] = DateTime.UtcNow.ToString("O");
        return Encoding.UTF8.GetBytes(output.ToJsonString(VocabularyBook.Json));
    }

    public static string DeviceKey(string deviceId) => $"{Prefix}device-{deviceId}.json";
}
