using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MemberWallet.Domain;
using MemberActionReference = XKOVA.Browser.MemberActionReference;
using XKOVA.SDK;
using XKOVA.SDK.MemberBff;
using XKOVA.SDK.Models;

namespace MemberWallet.Infrastructure;

public sealed record PaymentReview(string Recipient, string Gross, string Net, string Fee, DateTimeOffset Expires);
public sealed record FundingTerms(string Savings, string Pool, string Amount);
public sealed record ActionState(string Reference, string Session, WalletSnapshot Snapshot, DateTimeOffset Created,
    PaymentReview? Review = null, FundingTerms? Funding = null, string? Resource = null, string? Status = null,
    string? Transaction = null, string? Pending = null)
{
    public override string ToString() => "Member operation";
    public string Lifecycle => Funding != null ? "FundingRequestState" : "PaymentStatus";
    public bool Finished => Status != null && (Lifecycles.IsTerminal(Lifecycle, Status) || Lifecycles.IsSuccess(Lifecycle, Status));
    public bool CanDiscard => Finished || Pending == null && Resource == null;
    public ActionView Public(string session) => new(Reference, Snapshot, Review, Funding?.Amount,
        Status, Transaction, Pending, Finished, Session == session, Resource);
}
public sealed record ActionView(string Version, WalletSnapshot Wallet, PaymentReview? Review, string? FundingAmount,
    string? Status, string? Transaction, string? Pending, bool Finished, bool SameSession, string? Resource);

/// <summary>One active operation per verified account holder. Intent and request keys survive browser and server restarts.</summary>
public sealed class SandboxPayments(SandboxSettings settings, MemberLogin login, XKOVAMemberBffClient bff, PaymentSigning signing)
{
    private readonly Intents intents = new(settings.Vault);
    private readonly RecordStore<ActionState> store = new(settings.Vault, "operations", s =>
        s.Pending != null || (s.Resource != null && !s.Finished) ? DateTimeOffset.MaxValue : s.Created.AddDays(30));

    public Task<(ActionView View, string? Next)> Run(ResolvedMemberResources<MemberBinding> resolved, string session,
        Command? command, HttpResponse response, CancellationToken token)
    {
        var member = resolved.Resources;
        var owner = member.AccountHolderId;
        return store.RunExclusiveAsync<(ActionView, string?)>(owner, async ct =>
        {
            var old = await store.GetAsync(owner, ct);
            var asset = await SandboxAsset.Select(settings, settings.Deployment, ct);
            var wallet = await WalletSnapshot.Read(member, asset, ct);
            var state = old ?? Fresh();
            string? next = null;
            ActionState Fresh() => new(MemberActionReference.Create(), session, wallet, DateTimeOffset.UtcNow);
            async Task Save(ActionState updated)
            {
                if (old == null) await store.PutAsync(owner, updated, CancellationToken.None);
                else await store.ReplaceAsync(owner, updated, CancellationToken.None);
                old = state = updated;
            }
            if (command == null)
            {
                if (state.Resource != null) await Save(await Inspect(member, state, ct));
                else if (old == null || state.Pending == null && state.Review == null && (state.Session != session ||
                    !SameWallet(state.Snapshot, wallet) || !state.Snapshot.Missing.SequenceEqual(wallet.Missing))) await Save(Fresh());
                return (state.Public(session) with { Wallet = wallet }, null);
            }
            if (old == null || command.Version != state.Reference) throw new WalletError("This page is stale. Refresh the wallet.");
            if (command.Action == "dismiss" && state.CanDiscard)
            {
                await Save(Fresh());
                return (state.Public(session), null);
            }
            if (session != state.Session || !SameWallet(state.Snapshot, wallet) || !state.Snapshot.Missing.SequenceEqual(wallet.Missing))
                throw new WalletError("The session, asset or wallet changed. Refresh before continuing.");
            if (state.Resource == null && state.Review == null && state.Pending == null)
            {
                if (command.Action == "consent" && wallet.Missing.Length > 0)
                {
                    await member.Self.AcceptConsentsAsync(new()
                    {
                        Accepted = wallet.Missing.Select(p =>
                        new ConsentAccept { PolicyType = p.Type, Version = p.Version, Source = "sps_starter" }).ToList()
                    },
                        new() { IdempotencyKey = "consent-" + state.Reference }, ct);
                    await Save(Fresh());
                }
                else if (command.Action == "provision" && wallet.Missing.Length == 0 && !wallet.Ready)
                {
                    await member.Self.EnsureWalletProvisioningAsync(new() { IdempotencyKey = "wallet-" + state.Reference }, ct);
                    await Save(Fresh());
                }
                else if (command.Action == "fund" && wallet.Ready && asset.Funding)
                {
                    var units = Amounts.Units(command.Amount, 2);
                    if (units > 10000) throw new WalletError("Funding is limited to 100.00 sandbox USD.");
                    var bank = await member.Self.SandboxBankingContextAsync(ct);
                    if (bank?.AccountHolderId != owner) throw new WalletError("Savings ownership mismatch.", 403);
                    await Save(state with
                    {
                        Funding = new(bank.SavingsBankAccountId, bank.PoolBankAccountId, Amounts.Text(units, 2)),
                        Created = DateTimeOffset.UtcNow,
                        Pending = "Funding"
                    });
                }
                else if (command.Action == "review" && wallet.Ready)
                {
                    var review = await Review(member, session, state, command, ct);
                    await Save(state with { Review = review });
                }
                else throw new WalletError("This action is unavailable.");
            }
            else if (command.Action == "authorize" && state.Review != null && state.Pending is null or "Payment" && wallet.Ready)
            {
                if (state.Review.Expires <= DateTimeOffset.UtcNow || login.ActionPolicy == null)
                    throw new WalletError("Review expired or fresh authorization is unavailable.");
                if (state.Resource == null)
                {
                    using var manager = await Manager(session, ct);
                    await Save(state with { Pending = "Payment" });
                    var saved = await manager.PrepareAsync(state.Reference, ct);
                    if (saved.Prepared is not { ResourceType: "payment", Action: "sign" } prepared) throw new WalletError("Payment status unavailable.");
                    await Save(state with { Resource = prepared.ResourceId, Pending = null });
                }
                await Save(await Inspect(member, state, ct));
                if (state.Status == "pending_sign")
                    next = await signing.Begin(resolved, session, state, response, ct);
            }
            else if (!(command.Action == "recover" && state.Pending == "Funding" && wallet.Ready))
                throw new WalletError("Open the saved operation and check its status.");
            if (state.Pending == "Funding")
            {
                var result = await Fund(member, state, ct);
                await Save(ApplyFunding(state, result, owner));
            }
            return (state.Public(session), next);
        }, token);
    }

    private static bool SameWallet(WalletSnapshot a, WalletSnapshot b) =>
        a.Asset == b.Asset && a.WalletId == b.WalletId && a.Address == b.Address && a.Ready == b.Ready;

    private async Task<XKOVAMemberActionIntents> Manager(string session, CancellationToken ct) =>
        await bff.ResolveActionIntentsAsync(session, login.Sessions, intents, ct) ?? throw new WalletError("Sign in again.", 401);

    private async Task<PaymentReview> Review(XKOVAMemberResources member, string session, ActionState state, Command input, CancellationToken ct)
    {
        var wallet = state.Snapshot;
        var asset = wallet.Asset;
        var recipient = input.Recipient;
        if (recipient == null || !Regex.IsMatch(recipient, @"\A0x[0-9a-fA-F]{40}\z") || recipient[2..].All(c => c == '0') ||
            recipient.Equals(wallet.Address, StringComparison.OrdinalIgnoreCase)) throw new WalletError("Enter a different test wallet address.");
        var amount = Amounts.Text(Amounts.Units(input.Amount, asset.Decimals), asset.Decimals);
        var request = new PaymentQuoteRequest
        {
            AccountHolderId = member.AccountHolderId,
            FromWalletId = wallet.WalletId!,
            ToAddress = recipient,
            TokenDeploymentId = asset.Id,
            GrossAmount = amount,
            ChainRef = asset.Chain,
            Channel = "end_user_web"
        };
        var quote = await member.Payments.QuotePaymentAsync(request, cancellationToken: ct);
        var simulation = await member.Payments.SimulatePaymentAsync(request, cancellationToken: ct);
        if (simulation is not { WouldSucceed: true, BalanceSufficient: true } || quote == null ||
            quote.ComplianceDecision is { IsSet: true, Value: "block" } || quote.WithinLimits is { IsSet: true, Value: false })
            throw new WalletError("Check your balance, payment limits and member requirements.");
        var fees = simulation.Fees;
        if (Amounts.Units(fees.GrossAmount, 18) != Amounts.Units(amount, 18) ||
            Amounts.Units(fees.NetAmount, 18) + Amounts.Units(fees.TotalFeeAmount, 18, true) != Amounts.Units(amount, 18))
            throw new WalletError("The simulation does not match the requested payment.");
        using var manager = await Manager(session, ct);
        var saved = await manager.CreateAsync(new()
        {
            Reference = state.Reference,
            BrowserOrigin = settings.Origin,
            ReviewUri = settings.Origin + "/",
            Request = new MemberPaymentIntentRequest(new PaymentCreate
            {
                AccountHolderId = member.AccountHolderId,
                FromWalletId = wallet.WalletId!,
                ToAddress = recipient,
                TokenDeploymentId = asset.Id,
                GrossAmount = amount,
                ChainRef = asset.Chain,
                Channel = "end_user_web",
                DisplayType = "p2p_send"
            }),
            Review = new Dictionary<string, string>
            {
                ["recipient"] = recipient,
                ["asset"] = asset.Id,
                ["amount"] = amount,
                ["wallet"] = wallet.WalletId!,
                ["chain_ref"] = asset.Chain,
                ["estimated_fee"] = fees.TotalFeeAmount,
                ["estimated_net"] = fees.NetAmount
            }
        }, ct);
        var expiry = saved.ExpiresAt;
        if (quote.ExpiresAt.IsSet && DateTimeOffset.Parse(quote.ExpiresAt.Value, CultureInfo.InvariantCulture) is var until && until < expiry)
            expiry = until;
        return new(recipient, amount, fees.NetAmount, fees.TotalFeeAmount, expiry);
    }

    private static async Task<FundingRequest> Fund(XKOVAMemberResources member, ActionState state, CancellationToken ct)
    {
        if (state.Created.AddHours(1) <= DateTimeOffset.UtcNow) throw new WalletError("Check the original funding request before continuing.");
        var terms = state.Funding!;
        var body = new FundingRequestCreate
        {
            AccountHolderId = member.AccountHolderId,
            Fiat = "USD",
            Stablecoin = "dUSDC",
            FiatAmount = terms.Amount,
            Chain = new ChainRef(JsonSerializer.SerializeToElement(new { kind = "evm", chain_id = long.Parse(state.Snapshot.Asset.Chain, CultureInfo.InvariantCulture) })),
            SourceBankAccountId = terms.Savings,
            PoolBankAccountId = terms.Pool,
            DestinationAddress = state.Snapshot.Address!
        };
        return await member.Ramps.CreateFundingRequestAsync(body, options: new() { IdempotencyKey = "sps-funding-" + state.Reference }, cancellationToken: ct)
            ?? throw new WalletError("Funding status unknown.");
    }

    private ActionState ApplyFunding(ActionState state, FundingRequest result, string owner)
    {
        if (result.AccountHolderId != owner || result.WorkspaceId != settings.Workspace || result.Chain.Ref != state.Snapshot.Asset.Chain ||
            !result.Chain.IsTestnet || result.IdempotencyKey != "sps-funding-" + state.Reference ||
            string.IsNullOrEmpty(result.Id) || state.Resource != null && result.Id != state.Resource)
            throw new WalletError("Funding request binding rejected.", 403);
        return state with { Resource = result.Id, Pending = null, Status = result.State, Transaction = result.State == "settled" ? result.TransactionHash : null };
    }

    private async Task<ActionState> Inspect(XKOVAMemberResources member, ActionState state, CancellationToken ct)
    {
        if (state.Funding != null)
            return ApplyFunding(state, await member.Ramps.GetFundingRequestAsync(state.Resource!, ct) ?? throw new WalletError("Funding status unavailable."), member.AccountHolderId);
        var payment = await member.Payments.GetPaymentAsync(state.Resource!, cancellationToken: ct);
        return CheckPayment(state, payment, member.AccountHolderId);
    }

    public static ActionState CheckPayment(ActionState state, Payment? payment, string accountHolderId)
    {
        var review = state.Review!;
        if (payment == null || payment.Id != state.Resource || payment.FromAccountHolderId != accountHolderId ||
            payment.FromWalletId != state.Snapshot.WalletId || !payment.FromWalletAddress.Equals(state.Snapshot.Address, StringComparison.OrdinalIgnoreCase) || payment.TokenDeploymentId != state.Snapshot.Asset.Id ||
            payment.Chain.Ref != state.Snapshot.Asset.Chain || !payment.Chain.IsTestnet ||
            !payment.ToAddress.Equals(review.Recipient, StringComparison.OrdinalIgnoreCase) ||
            Amounts.Units(payment.GrossAmount, 18) != Amounts.Units(review.Gross, 18) ||
            Amounts.Units(payment.NetAmount, 18) != Amounts.Units(review.Net, 18))
            throw new WalletError("Payment differs from the saved review. Do not sign.");
        return state with { Status = payment.Status, Transaction = payment.TxRef };
    }
}
