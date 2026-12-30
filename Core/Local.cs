using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
namespace Picture;

// Only for the offline development build. Never ship this signer as a release authority.
public sealed class Local : IAsyncDisposable
{
    readonly WebApplication server;
    readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    readonly Dictionary<(string, int), byte[]> packages = new();
    readonly Dictionary<(string, int), Signed> manifests = new();
    readonly Dictionary<string, (string product, DateTimeOffset until)> tickets = new();
    string session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    bool active;
    public int Version = 1;
    public TimeSpan TicketLifetime = TimeSpan.FromSeconds(30);
    readonly string capability = Guid.NewGuid().ToString("N");
    public Client Connect()
    {
        var api = new Client(Address);
        api.Http.DefaultRequestHeaders.Add("X-Preview", capability);
        return api;
    }
    public string? Restore(string file)
    {
        if (!File.Exists(file))
            return null;
        var data = System.Text.Encoding.UTF8.GetString(Vault.Read(file)).Split('|');
        if (data.Length != 2 || long.Parse(data[1]) < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return null;
        return active && data[0] == session ? session : null;
    }
    public bool Corrupt, Drop, NoRange;
    public long LastOffset;
    public List<Product> Products = [
    new("aurora","Project Aurora","GAME",false,"First light","New landscape • improved startup"),
 new("summit","Project Summit","GAME",true,"The ascent begins","Online session check • new routes"),
 new("tools","Picture Tools","APP",false,"A closer look","Image inspector • local files only")];
    public byte[] Anchor => key.ExportSubjectPublicKeyInfo();
    public Uri Address => new(server.Urls.Single());
    public Local(string probe, string home)
    {
        Directory.CreateDirectory(home);
        var remembered = Path.Combine(home, "session");
        if (File.Exists(remembered))
            try
            {
                var saved = System.Text.Encoding.UTF8.GetString(Vault.Read(remembered)).Split('|');
                if (saved.Length == 2 && long.Parse(saved[1]) > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                {
                    session = saved[0];
                    active = true;
                }
            }
            catch (Exception e) when (e is CryptographicException or FormatException or OverflowException)
            {
                File.Move(remembered, remembered + "." + Guid.NewGuid().ToString("N") + ".invalid");
            }
        var secret = Path.Combine(home, "demo.key");
        if (File.Exists(secret))
            key.ImportPkcs8PrivateKey(Vault.Read(secret), out _);
        else
            Vault.Write(secret, key.ExportPkcs8PrivateKey());
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        b.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        server = b.Build();
        server.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers["X-Preview"] != capability && !ctx.Request.Path.StartsWithSegments("/redeem"))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            await next(ctx);
        });
        server.MapGet("/products", () => Products);
        server.MapGet("/release/{id}", (string id) =>
        {
            lock (packages)
            {
                var k = (id, Version);
                if (!Products.Any(p => p.Id == id))
                    return Results.NotFound();
                if (!packages.ContainsKey(k))
                {
                    using var mem = new MemoryStream();
                    var files = new Dictionary<string, Entry>();
                    using (var zip = new ZipArchive(mem, ZipArchiveMode.Create, true))
                    {
                        void Add(string name, byte[] data)
                        {
                            var item = zip.CreateEntry(name, CompressionLevel.NoCompression);
                            item.LastWriteTime = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
                            using var stream = item.Open();
                            stream.Write(data);
                            files[name] = new(data.Length, Convert.ToHexString(SHA256.HashData(data)));
                        }
                        foreach (var file in Directory.GetFiles(probe, "TestProduct.*").Order().Where(x => !x.EndsWith(".pdb")))
                            Add(Path.GetFileName(file), File.ReadAllBytes(file));
                        Add("product.json", JsonSerializer.SerializeToUtf8Bytes(new
                        {
                            id,
                            version = k.Version
                        }));
                        var length = (k.Version + 1) * 1024 * 1024;
                        var sample = zip.CreateEntry("sample.bin", CompressionLevel.NoCompression);
                        sample.LastWriteTime = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        using var payload = sample.Open();
                        var buffer = new byte[65536];
                        for (int i = 0; i < length; i += buffer.Length)
                        {
                            payload.Write(buffer);
                            hash.AppendData(buffer);
                        }
                        files["sample.bin"] = new(length, Convert.ToHexString(hash.GetHashAndReset()));
                    }
                    var bytes = packages[k] = mem.ToArray();
                    var body = JsonSerializer.SerializeToUtf8Bytes(new Release(id, k.Version, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)), files, DateTimeOffset.UtcNow.AddDays(1)));
                    manifests[k] = new(Convert.ToBase64String(body), Convert.ToBase64String(key.SignData(body, HashAlgorithmName.SHA256)));
                }
                return Results.Json(manifests[k]);
            }
        });
        bool Valid(HttpContext c) => active && c.Request.Headers.Authorization == "Bearer " + session;
        server.MapGet("/package/{id}/{v:int}", async (HttpContext c, string id, int v) =>
        {
            if (Products.Single(x => x.Id == id).Login && !Valid(c))
            {
                c.Response.StatusCode = 401;
                return;
            }
            byte[] data;
            lock (packages)
            {
                if (!packages.Remove((id, v), out var found))
                {
                    c.Response.StatusCode = 404;
                    return;
                }
                data = found;
                manifests.Remove((id, v));
            }
            if (Corrupt)
            {
                data = data.ToArray();
                data[0] ^= 1;
            }
            int offset = 0;
            var range = c.Request.Headers.Range.ToString();
            if (!NoRange && range.StartsWith("bytes=") && int.TryParse(range[6..].TrimEnd('-'), out offset))
            {
                if (offset < 0 || offset >= data.Length)
                {
                    c.Response.StatusCode = 416;
                    return;
                }
                c.Response.StatusCode = 206;
                c.Response.Headers.ContentRange = $"bytes {offset}-{data.Length - 1}/{data.Length}";
            }
            LastOffset = offset;
            c.Response.ContentLength = data.Length - offset;
            for (int i = offset; i < data.Length; i += 65536)
            {
                await c.Response.Body.WriteAsync(data.AsMemory(i, Math.Min(65536, data.Length - i)), c.RequestAborted);
                if (Drop)
                {
                    c.Abort();
                    return;
                }
            }
        });
        server.MapPost("/demo/login", () => { if (!active) session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); active = true; return Results.Text(session); });
        server.MapPost("/logout", (HttpContext c) => { if (Valid(c)) { active = false; lock (tickets) tickets.Clear(); } return Results.Ok(); });
        server.MapPost("/ticket/{id}", (HttpContext c, string id) =>
        {
            if (!Valid(c))
                return Results.Unauthorized();
            string t = Guid.NewGuid().ToString("N");
            lock (tickets)
                tickets[t] = (id, DateTimeOffset.UtcNow + TicketLifetime);
            return Results.Text(t);
        });
        server.MapPost("/redeem/{id}", async (HttpContext c, string id) =>
        {
            using var sr = new StreamReader(c.Request.Body);
            var token = await sr.ReadToEndAsync();
            lock (tickets)
                return active && tickets.Remove(token, out var entry) && entry.product == id && entry.until > DateTimeOffset.UtcNow ? Results.Ok() : Results.Unauthorized();
        });
    }
    public Task Start() => server.StartAsync();
    public async ValueTask DisposeAsync()
    {
        await server.StopAsync();
        await server.DisposeAsync();
        key.Dispose();
    }
}
public sealed class Client(Uri uri) : IAccount, IDisposable
{
    public readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { BaseAddress = uri };
    public async Task<Product[]> Catalog() => await Http.GetFromJsonAsync<Product[]>("products") ?? [];
    async Task<string> Post(string url, string? session = null)
    {
        using var msg = new HttpRequestMessage(HttpMethod.Post, url);
        if (session != null)
            msg.Headers.Authorization = new("Bearer", session);
        using var r = await Http.SendAsync(msg);
        return await r.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
    }
    public Task<string> SignIn() => Post("demo/login");
    public Task<string> Ticket(string session, string product) => Post("ticket/" + product, session);
    public Task Logout(string session) => Post("logout", session);
    public void Dispose() => Http.Dispose();
}

