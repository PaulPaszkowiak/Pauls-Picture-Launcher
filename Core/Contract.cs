namespace Picture;

public record Product(string Id, string Title, string Kind, bool Login, string News, string Notes);
public record Entry(long Size, string Sha);
public record Release(string Id, int Version, long Bytes, string Hash, Dictionary<string, Entry> Files, DateTimeOffset Until);
public record Signed(string Body, string Signature);
public record Transfer(long Done, long Total, double Rate, string Stage);
public interface IAccount
{
    Task<string> SignIn();
    Task<string> Ticket(string session, string product);
    Task Logout(string session);
}

