using System.Globalization;
using System.Numerics;
using MemberWallet.Domain;
using XKOVA.SDK;
using XKOVA.SDK.MemberBff;
using XKOVA.SDK.Models;

namespace MemberWallet.Infrastructure;

public sealed record SandboxAsset(string Id, string Symbol, string Contract, string Chain, string Network, int Decimals, bool Funding)
{
    public static IEnumerable<SandboxAsset> Eligible(IEnumerable<Chain> networks, IEnumerable<WorkspaceToken> assets)
    {
        foreach (var asset in assets)
        {
            var chain = networks.SingleOrDefault(x => x.ChainRef == asset.ChainRef && x.Id == asset.ChainId);
            if (chain is not { Kind: "evm", IsTestnet: true, Status: "active" or "ready" } ||
                !long.TryParse(chain.ChainRef, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                id is <= 0 or > 9007199254740991 || id.ToString(CultureInfo.InvariantCulture) != chain.ChainRef ||
                !asset.RailsEligible || asset.AssetStandard != "fungible" || asset.Certification.DirectSend != "certified" ||
                asset.Decimals is not { } decimals || decimals < 0 || decimals > 18) continue;
            yield return new(asset.TokenDeploymentId, asset.TokenSymbol, asset.ContractRef, chain.ChainRef, chain.Name,
                (int)decimals, asset.SandboxRampAvailable && asset.TokenSymbol == "dUSDC");
        }
    }

    public static async Task<SandboxAsset> Select(SandboxSettings settings, string deployment, CancellationToken token)
    {
        using var client = XKOVAClient.ForTenant(settings.Api with { TenantOnly = true });
        var chains = await client.Chains.ListAvailableChainsAsync(token);
        var assets = await client.WorkspaceTokens.ListWorkspaceTokensAsync(token);
        return Eligible(chains!.Data, assets!.Data).SingleOrDefault(a => a.Id == deployment)
            ?? throw new WalletError("Check the configured asset and test network in the sandbox workspace.");
    }
}

public sealed record PolicyLink(string Type, string Version, string Url);
public sealed record AssetBalance(string Value, string Standard, string? TokenId);
public sealed record WalletSnapshot(SandboxAsset Asset, string? WalletId, string? Address, bool Ready, AssetBalance[] Balances, PolicyLink[] Missing)
{
    public static Wallet? Owned(GetAccountHolderSelfWalletReadinessResponse status, string member, string chain)
    {
        if (status.Wallets.Any(w => w.AccountHolderId != member) ||
            status.Chains.Any(c => !status.Wallets.Any(w => w.Id == c.WalletId)))
            throw new WalletError("Wallet ownership could not be verified.", 403);
        var eligible = status.Wallets.Where(w => w.Chain.Ref == chain && w.Chain.IsTestnet && w.Chain.Kind == "evm" &&
            w.State == "active" && status.Chains.Any(c => c.Ready && c.WalletId == w.Id && c.Chain.Ref == chain && c.Chain.IsTestnet));
        return eligible.OrderBy(w => w.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    public static async Task<WalletSnapshot> Read(XKOVAMemberResources member, SandboxAsset asset, CancellationToken token)
    {
        var consents = await member.Self.ConsentsAsync(token);
        if (consents?.AccountHolderId != member.AccountHolderId) throw new WalletError("Consent identity mismatch.", 403);
        var missing = consents.MissingConsents.Where(p => p.PolicyType != "marketing")
            .Select(p => new PolicyLink(p.PolicyType, p.Version, p.Url)).ToArray();
        if (missing.Length > 0) return new(asset, null, null, false, [], missing);
        var state = await member.Self.WalletReadinessAsync(token) ?? throw new WalletError("Check wallet status again.");
        var wallet = Owned(state, member.AccountHolderId, asset.Chain);
        if (wallet == null) return new(asset, null, null, false, [], []);
        var balances = await member.Self.BalanceAsync(token) ?? throw new WalletError("Balance unavailable.");
        var lines = balances.Balances.Where(row => row.WalletId == wallet.Id &&
            row.WalletAddress.Equals(wallet.Address, StringComparison.OrdinalIgnoreCase) &&
            row.TokenAddress.Equals(asset.Contract, StringComparison.OrdinalIgnoreCase) &&
            row.ChainId.ToString(CultureInfo.InvariantCulture) == asset.Chain).Select(row =>
        {
            if (row.Decimals != asset.Decimals || string.IsNullOrWhiteSpace(row.TokenStandard))
                throw new WalletError("Asset precision or token standard changed.");
            return new AssetBalance(Amounts.Text(BigInteger.Parse(row.Balance, NumberStyles.None, CultureInfo.InvariantCulture), asset.Decimals), row.TokenStandard, row.TokenId);
        }).ToArray();
        return new(asset, wallet.Id, wallet.Address, true, lines, []);
    }
}
