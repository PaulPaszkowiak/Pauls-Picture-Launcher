using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Picture;

public sealed class Library(Client api, byte[] anchor, string root)
{
    public int LimitKB = 1024;
    public long Reserve = 16 * 1024 * 1024;
    public bool FailHealth;
    public string Root => Path.GetFullPath(root);
    public string Folder(string id)
    {
        if (!Regex.IsMatch(id, @"\A[a-z][a-z0-9-]{0,40}\z"))
            throw new InvalidDataException();
        string dir = Path.Combine(Root, "PP-" + id);
        Safe(dir);
        return dir;
    }
    static void Safe(string path)
    {
        for (var p = new DirectoryInfo(path); p != null; p = p.Parent)
            if ((p.Exists || File.Exists(p.FullName)) && File.GetAttributes(p.FullName).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked path");
    }
    static void Put(string file, string text)
    {
        var tmp = file + "." + Guid.NewGuid().ToString("N");
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
        {
            fs.Write(System.Text.Encoding.UTF8.GetBytes(text));
            fs.Flush(true);
        }
        Safe(file);
        File.Move(tmp, file, true);
    }
    string Pointer(string id) => Path.Combine(Folder(id), "current");
    public string? Current(string id)
    {
        var p = Pointer(id);
        Safe(p);
        if (!File.Exists(p))
            return null;
        var s = File.ReadAllText(p);
        if (!Guid.TryParseExact(s, "N", out _))
            throw new InvalidDataException();
        var path = Path.Combine(Folder(id), s);
        Safe(path);
        return path;
    }
    public Release Verify(Signed signed, string id, bool fresh = true)
    {
        byte[] body = Convert.FromBase64String(signed.Body);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(anchor, out _);
        if (!key.VerifyData(body, Convert.FromBase64String(signed.Signature), HashAlgorithmName.SHA256))
            throw new CryptographicException();
        var r = JsonSerializer.Deserialize<Release>(body)!;
        if (r.Id != id || r.Version < 1 || (fresh && r.Until <= DateTimeOffset.UtcNow) || r.Bytes is <= 0 or > 536870912 || !r.Files.ContainsKey("TestProduct.exe") ||
        r.Files.Count > 100 || r.Files.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != r.Files.Count ||
        r.Files.Any(f => !Regex.IsMatch(f.Key, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z") || f.Key.EndsWith('.') || f.Value.Size < 0) ||
        r.Files.Values.Sum(f => f.Size) > 536870912)
            throw new InvalidDataException();
        return r;
    }
    Release Read(string path, string id)
    {
        Release From(string file)
        {
            Safe(file);
            return Verify(JsonSerializer.Deserialize<Signed>(File.ReadAllText(file)) ?? throw new InvalidDataException(), id, false);
        }
        try
        {
            return From(Path.Combine(path, "manifest"));
        }
        catch (Exception e) when (e is IOException or CryptographicException or JsonException or FormatException or InvalidDataException or ArgumentException)
        {
            return From(path + ".receipt");
        }
    }
    public int Version(string id) => Current(id) is { } p ? Read(p, id).Version : 0;
    public void CancelPartial(string id)
    {
        using var l = Lock(id);
        foreach (var file in Directory.GetFiles(Folder(id), "*.part"))
        {
            if (!Regex.IsMatch(Path.GetFileName(file), @"\A[A-F0-9]{64}\.part\z"))
                continue;
            Safe(file);
            File.Delete(file);
        }
    }
    static string Hash(string file)
    {
        Safe(file);
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    static bool Good(string path, Release r) => r.Files.All(pair =>
    {
        string f = Path.Combine(path, pair.Key);
        return File.Exists(f) && new FileInfo(f).Length == pair.Value.Size && Hash(f) == pair.Value.Sha;
    });
    public bool Check(string id) => Current(id) is { } p && Good(p, Read(p, id));
    public bool Running(string id)
    {
        var p = Current(id);
        if (p == null)
            return false;
        foreach (var proc in Process.GetProcessesByName("TestProduct"))
        {
            using (proc)
                try
                {
                    if (string.Equals(proc.MainModule?.FileName, Path.Combine(p, "TestProduct.exe"), StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (System.ComponentModel.Win32Exception) { return true; }
                catch (InvalidOperationException) { }
        }
        return false;
    }
    public async Task<Process> Launch(Product product, string? session, bool smoke = false, bool hold = false)
    {
        var id = product.Id;
        if (!Check(id) || Running(id))
            throw new InvalidOperationException("Check files or close product");
        var path = Current(id)!;
        var info = new ProcessStartInfo(Path.Combine(path, "TestProduct.exe")) { UseShellExecute = false, WorkingDirectory = path, RedirectStandardInput = true };
        if (hold)
            info.ArgumentList.Add("--hold");
        if (smoke)
            info.ArgumentList.Add("--smoke");
        string ticket = product.Login ? await api.Ticket(session ?? throw new UnauthorizedAccessException(), id) : "";
        var process = Process.Start(info)!;
        await process.StandardInput.WriteLineAsync(api.Http.BaseAddress!.AbsoluteUri);
        await process.StandardInput.WriteLineAsync(ticket);
        process.StandardInput.Close();
        return process;
    }
    FileStream Lock(string id)
    {
        var dir = Folder(id);
        Directory.CreateDirectory(dir);
        var marker = Path.Combine(dir, ".picture-local");
        if (!File.Exists(marker))
        {
            if (Directory.EnumerateFileSystemEntries(dir).Any())
                throw new IOException("Destination occupied");
            using var m = File.Open(marker, FileMode.CreateNew);
        }
        if (Running(id))
            throw new IOException("Product running");
        string l = Path.Combine(dir, "operation.lock");
        Safe(l);
        return File.Open(l, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    public async Task InstallRetry(string id, string? session, IProgress<Transfer>? progress, CancellationToken cancel)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                await Install(id, session, progress, cancel);
                return;
            }
            catch (Exception e) when (i < 2 && (e is HttpRequestException { StatusCode: null } or HttpIOException or EndOfStreamException))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (i + 1)), cancel);
            }
        }
    }
    public async Task Install(string id, string? session, IProgress<Transfer>? progress = null, CancellationToken cancel = default)
    {
        using var l = Lock(id);
        var signed = (await api.Http.GetFromJsonAsync<Signed>("release/" + id, cancel))!;
        var r = Verify(signed, id);
        if (r.Version < Version(id))
            throw new InvalidDataException("Downgrade");
        var dir = Folder(id);
        if (new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace < checked(Reserve + r.Bytes + r.Files.Values.Sum(x => x.Size)))
            throw new IOException("Storage");
        var part = Path.Combine(dir, r.Hash + ".part");
        Safe(part);
        long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (offset >= r.Bytes)
            offset = 0;
        using var req = new HttpRequestMessage(HttpMethod.Get, $"package/{id}/{r.Version}");
        if (session != null)
            req.Headers.Authorization = new("Bearer", session);
        if (offset > 0)
            req.Headers.Range = new(offset, null);
        using var res = await api.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancel);
        res.EnsureSuccessStatusCode();
        if (res.StatusCode == HttpStatusCode.OK)
            offset = 0;
        else if (res.StatusCode != HttpStatusCode.PartialContent || res.Content.Headers.ContentRange?.From != offset || res.Content.Headers.ContentRange?.Length != r.Bytes)
            throw new InvalidDataException();
        if (res.Content.Headers.ContentLength != r.Bytes - offset)
            throw new InvalidDataException();
        await using (var src = await res.Content.ReadAsStreamAsync(cancel))
        await using (var dest = File.Open(part, offset == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write, FileShare.None))
        {
            byte[] buf = new byte[65536];
            var watch = Stopwatch.StartNew();
            long done = offset;
            while (done < r.Bytes)
            {
                int n = await src.ReadAsync(buf, cancel);
                if (n == 0 || done + n > r.Bytes)
                    throw new EndOfStreamException();
                await dest.WriteAsync(buf.AsMemory(0, n), cancel);
                done += n;
                double elapsed = watch.Elapsed.TotalSeconds;
                progress?.Report(new(done, r.Bytes, (done - offset) / Math.Max(.001, elapsed), "download"));
                if (LimitKB > 0)
                {
                    var delay = (done - offset) / (LimitKB * 1024d) - elapsed;
                    if (delay > 0)
                        await Task.Delay(TimeSpan.FromSeconds(delay), cancel);
                }
            }
        }
        progress?.Report(new(r.Bytes, r.Bytes, 0, "verify"));
        if (Hash(part) != r.Hash)
        {
            File.Delete(part);
            throw new CryptographicException();
        }
        string name = Guid.NewGuid().ToString("N"), stage = Path.Combine(dir, name);
        Directory.CreateDirectory(stage);
        var receipt = JsonSerializer.Serialize(signed);
        Put(stage + ".receipt", receipt);
        Put(Path.Combine(stage, "manifest"), receipt);
        using (var zip = ZipFile.OpenRead(part))
        {
            if (zip.Entries.Count != r.Files.Count)
                throw new InvalidDataException();
            foreach (var entry in zip.Entries)
            {
                cancel.ThrowIfCancellationRequested();
                if (!r.Files.TryGetValue(entry.FullName, out var file) || entry.Length != file.Size)
                    throw new InvalidDataException();
                entry.ExtractToFile(Path.Combine(stage, entry.FullName));
            }
        }
        if (!Good(stage, r) || FailHealth || Running(id))
            throw new InvalidDataException("Activation refused");
        cancel.ThrowIfCancellationRequested();
        Put(Pointer(id), name);
        File.Delete(part);
    }
    public void Remove(string id)
    {
        using var l = Lock(id);
        var dir = Folder(id);
        var list = new List<(string, Release)>();
        foreach (var p in Directory.GetDirectories(dir))
        {
            if (!Guid.TryParseExact(Path.GetFileName(p), "N", out _) || (!File.Exists(Path.Combine(p, "manifest")) && !File.Exists(p + ".receipt")))
                continue;
            Safe(p);
            list.Add((p, Read(p, id)));
        }
        File.Delete(Pointer(id));
        foreach (var (path, r) in list)
        {
            foreach (var f in r.Files.Keys.Append("manifest"))
            {
                string file = Path.Combine(path, f);
                Safe(file);
                File.Delete(file);
            }
            File.Delete(path + ".receipt");
            if (!Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path);
        }
    }
}

