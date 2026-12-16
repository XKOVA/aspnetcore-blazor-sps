using System.Numerics;
using XKOVA.Browser;

namespace MemberWallet.Domain;

/// <summary>One isolated synthetic ledger per preview browser. No SDK client, provider or network.</summary>
public sealed class PreviewWallet(TimeProvider clock)
{
    private const int Precision = 6;
    private static readonly BigInteger Fee = 250_000;
    private readonly Lock gate = new();
    private readonly Dictionary<string, BigInteger> balances = new() { ["Alice"] = 0, ["Bob"] = 0 };
    private readonly Dictionary<string, BigInteger> funded = new() { ["Alice"] = 0, ["Bob"] = 0 };
    private readonly HashSet<string> wallets = [];
    private readonly Dictionary<string, Review> reviews = [];
    private readonly List<Entry> ledger = [];
    private string version = MemberActionReference.Create();
    private string? actor;

    private sealed record Entry(string Id, string Sender, string Recipient, BigInteger Amount,
        BigInteger Fee, DateTimeOffset At, string Outcome, string Status);
    private static string Text(BigInteger units) => Amounts.Text(units, Precision);
    private static string Other(string member) => member == "Alice" ? "Bob" : "Alice";
    private BigInteger Available(string member) => balances[member] - ledger
        .Where(item => item.Sender == member && item.Recipient != member && item.Status is "Pending" or "Unknown")
        .Aggregate(BigInteger.Zero, (held, item) => held + item.Amount + item.Fee);

    public WalletView Read()
    {
        lock (gate)
        {
            if (actor is null) return new(version, null, "", false, "Avalanche Fuji", "dUSDC", "0", "0", "", null, []);
            var activity = ledger.Where(entry => entry.Sender == actor || entry.Recipient == actor)
                .TakeLast(20).Reverse().Select(entry =>
                {
                    var outgoing = entry.Sender == actor;
                    var kind = entry.Sender == entry.Recipient ? "Funding" : outgoing ? "Sent" : "Received";
                    return new Receipt(entry.Id, kind, outgoing ? entry.Recipient : entry.Sender,
                        Text(entry.Amount), Text(outgoing ? entry.Fee : 0), entry.Status, entry.At);
                }).ToArray();
            var ready = wallets.Contains(actor);
            return new(version, actor, ready ? $"preview:{actor.ToLowerInvariant()}:wallet" : "", ready,
                "Avalanche Fuji", "dUSDC", Text(balances[actor]), Text(Available(actor)), Other(actor),
                reviews.GetValueOrDefault(actor), activity);
        }
    }

    /// <summary>One transition per server version. A stale browser must reconcile before acting.</summary>
    public WalletView Apply(Command command)
    {
        lock (gate)
        {
            if (command.Version != version) throw new WalletError("This view changed. Refresh to see the saved result.");
            if (command.Action == "login" && actor is null) actor = "Alice";
            else if (actor is null) throw new WalletError("Sign in to open your wallet.", 401);
            else if (command.Action is "logout" or "switch")
            {
                if (reviews.TryGetValue(actor, out var review)) reviews[actor] = review with { Stage = "Review" };
                actor = command.Action == "logout" ? null : Other(actor);
            }
            else if (command.Action == "provision") wallets.Add(actor);
            else if (!wallets.Contains(actor)) throw new WalletError("Create your preview wallet first.");
            else Transition(actor, command);
            version = MemberActionReference.Create();
            return Read();
        }
    }

    private void Transition(string member, Command input)
    {
        var now = clock.GetUtcNow();
        var current = reviews.GetValueOrDefault(member);
        if (input.Action == "reconcile")
        {
            var index = ledger.FindIndex(entry => entry.Id == input.Reference && entry.Sender == member);
            if (index < 0) throw new WalletError("This operation is unavailable.", 404);
            var entry = ledger[index];
            if (entry.Status is not ("Unknown" or "Pending")) return;
            if (entry.Status == "Unknown") { ledger[index] = entry with { Status = "Pending" }; return; }
            if (entry.Outcome == "Confirmed")
            {
                if (entry.Sender != entry.Recipient) balances[entry.Sender] -= entry.Amount + entry.Fee;
                balances[entry.Recipient] += entry.Amount;
            }
            ledger[index] = entry with { Status = entry.Outcome };
            return;
        }
        if (current is null)
        {
            if (ledger.Any(entry => entry.Sender == member && entry.Status is "Pending" or "Unknown"))
                throw new WalletError("Check the saved operation before starting another one.");
            if (ledger.Count >= 200) throw new WalletError("Preview limit reached. Start a new browser session.");
            var units = Amounts.Units(input.Amount, Precision);
            var reference = MemberActionReference.Create();
            if (input.Action == "fund")
            {
                if (units > 1_000_000_000 || funded[member] + units > 10_000_000_000)
                    throw new WalletError("The preview allows 1,000 dUSDC per deposit and 10,000 in total.", 400);
                funded[member] += units;
                ledger.Add(new(reference, member, member, units, 0, now, "Confirmed", "Pending"));
                return;
            }
            if (input.Action != "review" || input.Recipient != Other(member) ||
                input.Outcome is not ("Confirmed" or "Failed" or "Unknown"))
                throw new WalletError("Choose the other preview member and an outcome.", 400);
            if (units + Fee > Available(member)) throw new WalletError("Add enough funds to cover the payment and its fee.");
            reviews.Add(member, new(reference, Other(member), Text(units), Text(Fee), Text(units + Fee),
                input.Outcome, now.AddMinutes(5), "Review"));
            return;
        }
        if (input.Reference != current.Reference) throw new WalletError("Open your saved review to continue.");
        if (input.Action == "cancel") { reviews.Remove(member); return; }
        if (now >= current.ExpiresAt) throw new WalletError("This review expired. Cancel it and save a new review.");
        if (input.Action == "authorize" && current.Stage == "Review")
        {
            reviews[member] = current with { Stage = "Authorized" };
            return;
        }
        if (input.Action != "sign" || current.Stage != "Authorized") throw new WalletError("Complete fresh authorization first.");
        var amount = Amounts.Units(current.Amount, Precision);
        if (amount + Fee > Available(member)) throw new WalletError("The available balance changed. Review again.");
        ledger.Add(new(current.Reference, member, current.Recipient, amount, Fee, now,
            current.Outcome == "Failed" ? "Failed" : "Confirmed", current.Outcome == "Unknown" ? "Unknown" : "Pending"));
        reviews.Remove(member);
    }
}
