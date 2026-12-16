using System.Security.Cryptography;
using System.Text;
using MemberWallet.Infrastructure;
using Microsoft.Data.SqlClient;
using System.Data;
using XKOVA.SDK.MemberBff;

internal static class SqlServer
{
    public static async Task Run(string database, Action<bool, string> check)
    {
        // Require an explicit disposable test database. Never take the application's connection.
        var settings = new SqlConnectionStringBuilder(database);
        if (settings.InitialCatalog != "wallet_tests" || string.IsNullOrWhiteSpace(settings.DataSource))
            throw new InvalidOperationException("Use an isolated wallet_tests database.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token = timeout.Token;
        var secret = RandomNumberGenerator.GetBytes(32);
        Vault Connect() => new(database, secret, MemberRecords.Options());
        var vault = Connect();
        await vault.Migrate(token);
        await vault.Migrate(token);
        await EventTests.Sql(vault, token, check);
        var first = new Sessions(vault);
        var second = new Sessions(Connect());
        var id = Guid.NewGuid().ToString("N");
        var expires = DateTimeOffset.UtcNow.AddMinutes(30);
        var binding = new MemberBinding("https://provider.example", "test");
        var session = new StoredMemberSession<MemberBinding>(
            new("session", "member", "opaque-subject", expires, "confidential-test-token"),
            expires, binding)
        { RefreshCeilingExpiresAt = expires };

        await first.PutAsync(id, session, token);
        check(await second.GetAsync(id, token) == session, "session survives store restart with expiry ceiling");
        await using var db = new SqlConnection(database);
        await db.OpenAsync(token);
        await using var inspect = new SqlCommand("SELECT payload FROM dbo.wallet_records_v1 WHERE bucket='sessions' AND locator=@locator", db);
        inspect.Parameters.Add("@locator", SqlDbType.Binary, 32).Value = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes("wallet/v1\0sessions\0" + id));
        var box = (byte[])(await inspect.ExecuteScalarAsync(token))!;
        check(!Encoding.UTF8.GetString(box).Contains("confidential-test-token"), "no cleartext credential in database");
        var other = Guid.NewGuid().ToString("N");
        await using var copy = new SqlCommand("INSERT INTO dbo.wallet_records_v1 VALUES ('sessions',@locator,@box,@expiry)", db);
        copy.Parameters.Add("@locator", SqlDbType.Binary, 32).Value = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes("wallet/v1\0sessions\0" + other));
        copy.Parameters.Add("@box", SqlDbType.VarBinary, -1).Value = box;
        copy.Parameters.Add("@expiry", SqlDbType.DateTime2).Value = expires.UtcDateTime;
        await copy.ExecuteNonQueryAsync(token);
        await Reject<CryptographicException>(() => first.GetAsync(other, token), "row swap rejected");
        await first.DeleteAsync(other, token);
        await Reject<InvalidOperationException>(() => first.ReplaceAsync(other, session, token), "replace cannot recreate");
        await Reject<SqlException>(() => second.PutAsync(id, session, token), "insert cannot overwrite");

        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var original = first.RunExclusiveAsync<bool>(id, async ct =>
        {
            await first.ReplaceAsync(id, session with { PendingRefreshAttemptId = "one" }, ct);
            inside.SetResult();
            await release.Task.WaitAsync(ct);
            throw new TestFailure();
        }, token);
        await inside.Task.WaitAsync(token);
        check((await second.GetAsync(id, token))?.PendingRefreshAttemptId == "one", "checkpoint committed before callback returns");
        var waiting = second.RunExclusiveAsync(id, ct => second.GetAsync(id, ct), token);
        using var observe = new SqlCommand("SELECT APPLOCK_TEST('public',@name,'Exclusive','Session')", db);
        observe.Parameters.Add("@name", SqlDbType.NVarChar, 255).Value = "wallet/" + Convert.ToHexString((byte[])inspect.Parameters["@locator"].Value);
        try
        {
            check((int)(await observe.ExecuteScalarAsync(token))! == 0 && !waiting.IsCompleted, "independent SQL Server session cannot acquire held lock");
        }
        finally { release.TrySetResult(); }
        await Reject<TestFailure>(() => original, "callback failure propagates");
        check((await waiting)?.PendingRefreshAttemptId == "one", "checkpoint survives failed callback");

        var auth = new Authorizations(vault);
        var pending = new PendingMemberAuthorization<MemberBinding>("fingerprint", id, expires, "https://app.example/callback",
            MemberAuthorizationMode.ProviderProof, "verifier", "attempt", "oidc", "nonce", Stage: new("code", "proof", expires, binding));
        await auth.PutAsync(id, pending, token);
        check(await new Authorizations(Connect()).GetAsync(id, token) == pending, "staged proof survives restart in separate namespace");
        var done = new CompletedMemberAuthorization<MemberBinding>("fingerprint", id, expires, pending.RedirectUri, pending.Mode, "code");
        await auth.ReplaceAsync(id, done, token);
        check(await auth.GetAsync(id, token) == done, "completion removes staged proof");
        await auth.DeleteAsync(id, token);
        await second.DeleteAsync(id, token);
        check(await first.GetAsync(id, token) is null, "logout visible on other instance");
        await first.PutAsync(id, session with { ApplicationExpiresAt = expires.AddDays(-1) }, token);
        check(await vault.PurgeExpired(token) >= 1 && await first.GetAsync(id, token) is null, "expiry purge");

        async Task Reject<T>(Func<Task> action, string label) where T : Exception
        {
            try { await action(); }
            catch (T) { check(true, label); return; }
            throw new Exception(label);
        }
    }
    private sealed class TestFailure : Exception;
}
