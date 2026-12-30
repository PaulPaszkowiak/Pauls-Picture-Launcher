using Picture;
using System.Security.Cryptography;
using System.Net.Http.Json;
var dir = Path.GetFullPath("checks/" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
void Pass(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }
async Task Reject<T>(Func<Task> run, string name) where T : Exception
{
    try
    {
        await run();
    }
    catch (T) { Pass(true, name); return; }
    throw new Exception(name);
}
await using var server = new Local(Path.GetFullPath("Probe/bin/Release/net10.0-windows"), dir);
await server.Start();
using var api = server.Connect();
using (var unknown = new Client(server.Address)) await Reject<HttpRequestException>(() => unknown.SignIn(), "unknown caller");
var lib = new Library(api, server.Anchor, dir) { LimitKB = 0 };
var list = await api.Catalog();
server.Products.Add(new("extra", "Test", "APP", false, "", ""));
Pass((await api.Catalog()).Length == 4, "catalog extension");
var a = list[0].Id;
await Reject<HttpRequestException>(() => lib.Install("summit", null), "protected download");
server.Drop = true;
await Reject<IOException>(() => lib.Install(a, null), "network interruption");
server.Drop = false;
using var cts = new CancellationTokenSource();
await Reject<OperationCanceledException>(() => lib.Install(a, null, new Stop(cts), cts.Token), "pause");
var other = new Library(api, server.Anchor, dir) { LimitKB = 0 };
await other.Install(a, null);
Pass(server.LastOffset > 0 && lib.Check(a), "range resume in fresh library");
var file = Path.Combine(lib.Current(a)!, "sample.bin");
File.Delete(file);
Pass(!lib.Check(a), "missing");
await lib.Install(a, null);
File.WriteAllText(Path.Combine(lib.Current(a)!, "product.json"), "x");
Pass(!lib.Check(a), "changed");
await lib.Install(a, null);
Pass(lib.Check(a), "repair");
File.WriteAllText(Path.Combine(lib.Current(a)!, "manifest"), "broken");
Pass(lib.Check(a), "signed receipt fallback");
server.Version = 2;
server.Corrupt = true;
await Reject<CryptographicException>(() => lib.Install(a, null), "tampered package");
server.Corrupt = false;
var signed = (await api.Http.GetFromJsonAsync<Signed>("release/" + a))!;
await Reject<CryptographicException>(() => Task.Run(() => lib.Verify(signed with { Signature = Convert.ToBase64String(new byte[64]) }, a)), "signature");
lib.Reserve = long.MaxValue / 2;
await Reject<IOException>(() => lib.Install(a, null), "disk budget");
lib.Reserve = 0;
lib.FailHealth = true;
await Reject<InvalidDataException>(() => lib.Install(a, null), "failed activation");
Pass(lib.Version(a) == 1 && lib.Check(a), "rollback");
lib.FailHealth = false;
await lib.Install(a, null);
Pass(lib.Version(a) == 2, "update");
server.Version = 1;
await Reject<InvalidDataException>(() => lib.Install(a, null), "downgrade");
server.NoRange = true;
using (var stop = new CancellationTokenSource())
{
    await Reject<OperationCanceledException>(() => lib.Install("tools", null, new Stop(stop), stop.Token), "pause fallback");
    await lib.Install("tools", null);
    Pass(server.LastOffset == 0 && lib.Check("tools"), "full restart if no range");
}
server.NoRange = false;
var session = await api.SignIn();
var vault = Path.Combine(dir, "session");
Vault.Write(vault, System.Text.Encoding.UTF8.GetBytes(session));
Pass(System.Text.Encoding.UTF8.GetString(Vault.Read(vault)) == session, "DPAPI");
var ticket = await api.Ticket(session, "summit");
async Task<bool> Redeem() => (await api.Http.PostAsync("redeem/summit", new StringContent(ticket))).IsSuccessStatusCode;
Pass(await Redeem() && !await Redeem(), "single use");
server.TicketLifetime = TimeSpan.FromSeconds(-1);
ticket = await api.Ticket(session, "summit");
Pass(!await Redeem(), "expired ticket");
server.TicketLifetime = TimeSpan.FromSeconds(30);
using (var running = await lib.Launch(list[0], null, true, true))
{
    await Reject<IOException>(() => lib.Install(a, null), "running product lock");
    await running.WaitForExitAsync();
}
foreach (var p in list)
{
    if (p.Id != a)
        await lib.Install(p.Id, session);
    using var process = await lib.Launch(p, session, true);
    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
    Pass(process.ExitCode == 0, "launch " + p.Id);
}
var simulated = Path.Combine(dir, "bad-session");
Directory.CreateDirectory(simulated);
File.WriteAllText(Path.Combine(simulated, "session"), "broken");
await using (var invalid = new Local(Path.GetFullPath("Probe/bin/Release/net10.0-windows"), simulated))
{
    Pass(invalid.Restore(Path.Combine(simulated, "session")) == null, "corrupt session rejected");
}
await api.Logout(session);
await Reject<HttpRequestException>(() => api.Ticket(session, a), "logout");

using (var offline = new Client(new Uri("http://127.0.0.1:1")))
{
    var disconnected = new Library(offline, server.Anchor, dir);
    using var free = await disconnected.Launch(list[0], null, true);
    await free.WaitForExitAsync();
    Pass(free.ExitCode == 0, "offline start");
}
foreach (var p in list)
{
    var extra = Path.Combine(lib.Current(p.Id)!, "save");
    File.WriteAllText(extra, "saved");
    lib.Remove(p.Id);
    Pass(File.Exists(extra) && lib.Version(p.Id) == 0, "uninstall preserves save " + p.Id);
}
class Stop(CancellationTokenSource c) : IProgress<Transfer>
{
    public void Report(Transfer x) => c.Cancel();
}

