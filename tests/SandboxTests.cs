using System.Text.Json;
using System.Text.Json.Nodes;
using MemberWallet.Infrastructure;
using XKOVA.SDK.Models;

internal static class SandboxTests
{
    public static void Run(Action<bool, string> check, Action<Action, string> reject)
    {
        var ready = Fixture("getAccountHolderSelfWalletReadiness");
        var member = ready["wallets"]![0]!["account_holder_id"]!.GetValue<string>();
        Wallet? Owned() => WalletSnapshot.Owned(ready.Deserialize<GetAccountHolderSelfWalletReadinessResponse>()!, member, "43113");
        var wallet = Owned()!;
        check(wallet != null, "ready on selected test chain despite aggregate lag");
        ready["chains"]![0]!["ready"] = false;
        check(Owned() == null, "selected chain not ready");
        ready["chains"]![0]!["ready"] = true;
        ready["chains"]![0]!["chain"]!["ref"] = "1";
        check(Owned() == null, "another chain cannot establish readiness");
        ready["wallets"]![0]!["account_holder_id"] = "ah_bbbbbbbbbbbbbbbbbbbbbb";
        reject(() => Owned(), "foreign wallet in readiness");

        var data = Fixture("getPayment");
        Payment PaymentResult() => data.Deserialize<Payment>()!;
        var saved = PaymentResult();
        var asset = new SandboxAsset(saved.TokenDeploymentId, "dUSDC", "test", "43113", "Test chain", 6, true);
        var state = new ActionState("reference", "original", new(asset, wallet!.Id, wallet.Address, true, [], []), DateTimeOffset.UtcNow,
            new(saved.ToAddress, "2", "1.95", "0.05", DateTimeOffset.UtcNow.AddMinutes(5)), Resource: saved.Id);
        var projected = SandboxPayments.CheckPayment(state, saved, member);
        check(!projected.Finished && !projected.CanDiscard, "pending signature is not settlement");
        check(!state.Public("other").SameSession, "session changes do not transfer signing authority");
        var unknown = state with { Resource = null, Pending = "Payment" };
        check(!unknown.CanDiscard && !(unknown with { Pending = "Funding" }).CanDiscard, "ambiguous creates block replacement");
        foreach (var field in new[] { "to_address", "from_wallet_address", "gross_amount", "net_amount", "from_wallet_id", "from_account_holder_id", "token_deployment_id", "id" })
        {
            var previous = data[field]!.GetValue<string>();
            data[field] = field.EndsWith("amount", StringComparison.Ordinal) ? "1.96" : previous[..^1] + "b";
            reject(() => SandboxPayments.CheckPayment(state, PaymentResult(), member), "reject changed " + field);
            data[field] = previous;
        }
        data["status"] = "submission_unknown";
        check(!SandboxPayments.CheckPayment(state, PaymentResult(), member).Finished, "submission unknown remains open");
        data["status"] = "confirmed";
        check(SandboxPayments.CheckPayment(state, PaymentResult(), member).Finished, "authoritative confirmation");
        data["chain"]!["is_testnet"] = false;
        reject(() => SandboxPayments.CheckPayment(state, PaymentResult(), member), "production chain rejected");
        static JsonNode Fixture(string name)
        {
            using var file = typeof(SandboxTests).Assembly.GetManifestResourceStream("MemberWallet.Tests.Fixtures." + name + ".json")!;
            return JsonNode.Parse(file)!;
        }
    }
}
