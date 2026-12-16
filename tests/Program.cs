using MemberWallet.Domain;
using System.Numerics;

var passed = 0;
void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    passed++;
}
void Reject(Action action, string name)
{
    try { action(); } catch (WalletError) { Check(true, name); return; }
    throw new Exception("Expected refusal: " + name);
}
var clock = new Clock();
var app = new PreviewWallet(clock);
WalletView Send(string action, string? amount = null, string? recipient = null, string? outcome = null, string? reference = null)
    => app.Apply(new(action, app.Read().Version, reference, amount, recipient, outcome));

Check(Amounts.Units("0.500000000000000000", 6) == 500000, "18-digit quote stays exact");
Check(Amounts.Text(Amounts.Units("9007199254740993.000000000000000001", 18), 18) == "9007199254740993.000000000000000001", "over JavaScript integer precision");
foreach (var bad in new[] { "1.0000001", " 1", "1e3", "-1", "1.", ".5", "01", "0", "NaN", "1\n", "1,25", (BigInteger.One << 256).ToString() })
    Reject(() => Amounts.Units(bad, 6), "refuse invalid amount");
Reject(() => Send("fund", "1"), "requires sign in");
Send("login");
Reject(() => Send("fund", "1"), "wallet must be ready");
Send("provision");
var request = new Command("fund", app.Read().Version, Amount: "10");
var funding = app.Apply(request);
Check(funding.Available == "0" && funding.Activity.Single().Status == "Pending", "funding is pending");
Reject(() => app.Apply(request), "no duplicate funding");
Reject(() => Send("fund", "10"), "no new deposit while pending");
var fundingId = funding.Activity.Single().Reference;
Send("reconcile", reference: fundingId);
Check(Send("reconcile", reference: fundingId).Available == "10", "funding credits once");
Reject(() => Send("review", "10", "Bob", "Confirmed"), "fee required");
Reject(() => Send("review", "1", "Alice", "Confirmed"), "no self payment");
var review = Send("review", "2.50", "Bob", "Unknown").Current!;
Reject(() => Send("sign", reference: review.Reference), "sign in alone cannot sign");
Send("authorize", reference: review.Reference);
Send("switch");
Send("provision");
Reject(() => Send("authorize", reference: review.Reference), "member isolation");
Check(Send("switch").Current?.Stage == "Review", "fresh authorization not transferred");
Send("authorize", reference: review.Reference);
var sign = new Command("sign", app.Read().Version, review.Reference);
var sent = app.Apply(sign);
Check(sent.Balance == "10" && sent.Available == "7.25" && sent.Activity[0].Status == "Unknown", "ambiguous operation reserves funds");
Reject(() => app.Apply(sign), "no replay");
Check(Send("reconcile", reference: review.Reference).Activity[0].Status == "Pending", "unknown reconciles same id");
Check(Send("reconcile", reference: review.Reference).Balance == "7.25", "debit includes fee");
Check(Send("switch").Balance == "2.5", "credit excludes fee");
Send("switch");
var fail = Send("review", "1", "Bob", "Failed").Current!;
Send("authorize", reference: fail.Reference);
Send("sign", reference: fail.Reference);
Check(Send("reconcile", reference: fail.Reference).Available == "7.25", "failure releases reservation");
var expiry = Send("review", "1", "Bob", "Confirmed").Current!;
clock.Advance();
Reject(() => Send("authorize", reference: expiry.Reference), "expired review");
Send("cancel", reference: expiry.Reference);
Check(Send("logout").Member is null && app.Read().Activity.Length == 0, "logout clears view");
await ProviderTests.Run(Check);
await EventTests.Run(Check);
SandboxTests.Run(Check, Reject);
if (Environment.GetEnvironmentVariable("WALLET_TEST_SQLSERVER") is { Length: > 0 } database) await SqlServer.Run(database, Check);
Console.WriteLine($"{passed} checks passed");
sealed class Clock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public void Advance() => now = now.AddMinutes(5);
    public override DateTimeOffset GetUtcNow() => now;
}
