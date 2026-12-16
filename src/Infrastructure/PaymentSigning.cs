using Microsoft.AspNetCore.WebUtilities;
using MemberWallet.Domain;
using XKOVA.SDK.MemberBff;

namespace MemberWallet.Infrastructure;

public sealed record FreshAction(string SubjectDigest, string Nonce, Assurance Policy, DateTimeOffset Expires, bool Exchanged = false)
{
    public override string ToString() => "Confidential member action";
}

public sealed class PaymentSigning(SandboxSettings settings, MemberLogin login, Provider provider, XKOVAMemberBffClient bff)
{
    private readonly Ceremonies ceremonies = new(settings.Vault);
    private readonly RecordStore<FreshAction> actions = new(settings.Vault, "fresh", f => f.Expires);

    public async Task<string> Begin(ResolvedMemberResources<MemberBinding> resolved, string session, ActionState payment,
        HttpResponse response, CancellationToken ct)
    {
        var policy = login.ActionPolicy ?? throw new WalletError("Check the application action policy.");
        var subject = resolved.Session.ApplicationData.SubjectDigest ?? throw new WalletError("Sign in again.");
        var start = await bff.BeginMemberActionAsync(new("payment", payment.Resource!, "sign", settings.Origin, settings.ActionCallback,
            session, settings.Origin + "/", settings.Origin + "/", "redirect"), login.Sessions, ceremonies, ct);
        if (start is not MemberExternalActionStart external || external.Issuer != settings.Trust.Issuer ||
            external.Audience != settings.Trust.ClientId || external.MaxAuthAgeSeconds <= 0)
            throw new WalletError("Check the OIDC action provider and assurance settings.");
        var acr = external.RequiredAcrValues.ToArray();
        if (policy.Acr.Length > 0 && acr.Length > 0)
        {
            acr = acr.Intersect(policy.Acr, StringComparer.Ordinal).ToArray();
            if (acr.Length == 0) throw new WalletError("Fresh authorization policies differ.");
        }
        else if (acr.Length == 0) acr = policy.Acr;
        var exact = new Assurance(Math.Min(policy.MaxAge, checked((int)external.MaxAuthAgeSeconds)), acr,
            external.RequiredAmrValues.Union(policy.Amr, StringComparer.Ordinal).ToArray(), true);
        await actions.PutAsync(start.State, new(subject, external.Nonce, exact, DateTimeOffset.Parse(start.ExpiresAt)), ct);
        MemberLogin.SetFlow(response, start.State);
        return provider.Start(start.State, external.Nonce, external.CodeChallenge, settings.ActionCallback, exact);
    }

    /// <summary>Only the browser visits the one-time exchange. A successful redirect never settles a payment.</summary>
    public Task<string> Complete(HttpContext context, CancellationToken token)
    {
        var callback = new Uri(settings.ActionCallback + context.Request.QueryString.Value);
        var flow = MemberBrowserSecurity.ReadMemberCallbackFlow(context.Request.Headers.Cookie, MemberLogin.Prefix, callback)
            ?? throw new WalletError("Action callback expired.");
        return actions.RunExclusiveAsync(flow.State, async ct =>
        {
            var action = await actions.GetAsync(flow.State, ct);
            if (action == null || action.Expires <= DateTimeOffset.UtcNow) throw new WalletError("Action expired.");
            var result = await bff.CompleteMemberActionAsync(callback, flow.State, login.Sessions, ceremonies, async (input, cancel) =>
            {
                if (action.Exchanged || input.RedirectUri != settings.ActionCallback || input.Nonce != action.Nonce)
                    throw new WalletError("Start fresh authorization for the existing payment.");
                await actions.ReplaceAsync(flow.State, action with { Exchanged = true }, cancel);
                return new(await provider.Exchange(input.Code, input.CodeVerifier, input.RedirectUri, input.Nonce,
                    action.Policy, action.SubjectDigest, cancel));
            }, ct);
            var url = new Uri(result.SigningUrl);
            if (url.Scheme != "https" || url.Host != "sign.xkova.com" || !url.IsDefaultPort ||
                result.ApplicationReturnUri != settings.Origin + "/") throw new WalletError("Unexpected signing destination.");
            var exchange = new Uri(url, "/api/member-action/exchange");
            await actions.DeleteAsync(flow.State, ct);
            context.Response.Headers.Append("Set-Cookie", MemberBrowserSecurity.SerializeClearedMemberSessionCookie(flow.CookieName));
            return QueryHelpers.AddQueryString(exchange.AbsoluteUri, new Dictionary<string, string?>
            {
                ["code"] = result.SigningExchangeCode,
                ["return_to"] = result.ApplicationReturnUri
            });
        }, token);
    }
}
