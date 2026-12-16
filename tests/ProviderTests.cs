using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MemberWallet.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;

internal static class ProviderTests
{
    public static async Task Run(Action<bool, string> check)
    {
        using var rsa = RSA.Create(2048);
        using var other = RSA.Create(2048);
        const string tenant = "aaaaaaaa-1111-4222-8333-aaaaaaaaaaaa";
        const string clientId = "bbbbbbbb-1111-4222-8333-bbbbbbbbbbbb";
        var trust = Trust.Entra(tenant, clientId, "test-only");
        var issuer = trust.Issuer;
        foreach (var directory in new[] { "common", "organizations", "consumers", Guid.Empty.ToString() })
        {
            try { Trust.Entra(directory, clientId, "unused"); throw new Exception("Invalid tenant accepted"); }
            catch (ArgumentException) { check(true, "refused tenant " + directory); }
        }
        var verifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var policy = new Assurance(60, ["high"], ["phr"], true);
        var pub = rsa.ExportParameters(false);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string Make(Action<Dictionary<string, object>>? change = null, RSA? signer = null)
        {
            var claims = new Dictionary<string, object>
            {
                ["iss"] = issuer,
                ["aud"] = clientId,
                ["tid"] = tenant,
                ["ver"] = "2.0",
                ["sub"] = "subject-A",
                ["iat"] = now,
                ["exp"] = now + 90,
                ["auth_time"] = now,
                ["nonce"] = "nonce",
                ["acr"] = "high",
                ["amr"] = new[] { "phr" }
            };
            change?.Invoke(claims);
            var raw = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new { alg = "RS256", kid = "demo" })) + "." +
                Base64UrlEncoder.Encode(JsonSerializer.Serialize(claims));
            return raw + "." + Base64UrlEncoder.Encode((signer ?? rsa).SignData(Encoding.ASCII.GetBytes(raw), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }
        var requests = 0;
        using var client = new HttpClient(new FakeProvider(async request =>
        {
            switch (request.RequestUri?.AbsoluteUri)
            {
                case var url when url == issuer + "/.well-known/openid-configuration":
                    return new
                    {
                        issuer,
                        jwks_uri = trust.Keys,
                        authorization_endpoint = trust.Authorization,
                        token_endpoint = trust.Token,
                        id_token_signing_alg_values_supported = new[] { "RS256" },
                        response_types_supported = new[] { "code" }
                    };
                case var keysUrl when keysUrl == trust.Keys:
                    return new
                    {
                        keys = new[] { new { kty = "RSA", kid = "demo", use = "sig",
                        n = Base64UrlEncoder.Encode(pub.Modulus!), e = Base64UrlEncoder.Encode(pub.Exponent!) } }
                    };
                case var tokenUrl when tokenUrl == trust.Token:
                    requests++;
                    var data = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync());
                    if (Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(data["code_verifier"].ToString()))) != challenge)
                        throw new InvalidOperationException("PKCE mismatch");
                    check(data["code_verifier"] == verifier && data["client_secret"] == trust.ClientSecret && data["code"] == "code", "confidential PKCE code exchange");
                    return new { id_token = Make() };
                default: throw new Exception("Unexpected provider call.");
            }
        }));
        var provider = new Provider(client, trust);
        await provider.VerifyDiscovery(default);
        const string callback = "https://localhost:7443/login/return";
        var start = new Uri(provider.Start("state", "nonce", challenge, callback, policy));
        var query = QueryHelpers.ParseQuery(start.Query);
        check(query["code_challenge_method"] == "S256" && query["prompt"] == "login" && query["nonce"] == "nonce" &&
            query["code_challenge"] == challenge && query["state"] == "state" && query["redirect_uri"] == callback && !query.ContainsKey("client_secret"), "fresh authorization pins nonce and PKCE without secret");
        var proof = await provider.Exchange("code", verifier, callback, "nonce", policy, null, default);
        var identity = await provider.Verify(proof, "nonce", policy, default);
        check(identity.Subject == "subject-A" && requests == 1, "staged proof revalidation without code reuse");
        await Reject(() => provider.Exchange("code", verifier, callback, "nonce", policy, new IdentityProof("subject-B").Digest, default), "other subject");
        await Reject(() => provider.Exchange("code", "wrong-verifier", callback, "nonce", policy, null, default), "altered PKCE verifier");
        await Reject(() => provider.Verify(Make(c => c.Remove("auth_time")), "nonce", policy, default), "missing authentication time");
        await Reject(() => provider.Verify(Make(c => c.Remove("nonce")), "nonce", policy, default), "missing nonce");
        await Reject(() => provider.Verify(Make(signer: other), "nonce", policy, default), "wrong signing key");
        await Reject(() => new Provider(client, trust with { Token = issuer + "/other" }).VerifyDiscovery(default), "discovery endpoint change");
        foreach (var (claim, bad) in new (string, object)[]
        {
            ("tid",clientId),("ver","1.0"),("iss",issuer+"/"),("aud","other"),("aud",new[]{clientId,"other"}),("azp","other"),("token_use","access"),("sub",""),
            ("nonce","different"),("exp",now-10),("iat",now+30),("auth_time",now-70),("acr","low"),("amr",new[] {"pwd"}),("amr","phr")
        })
            await Reject(() => provider.Verify(Make(c => c[claim] = bad), "nonce", policy, default), claim);
        async Task Reject(Func<Task> act, string reason)
        {
            try { await act(); }
            catch (InvalidOperationException) { check(true, "refused " + reason); return; }
            throw new Exception("Accepted " + reason);
        }
    }

    private sealed class FakeProvider(Func<HttpRequestMessage, Task<object>> reply) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            new() { Content = JsonContent.Create(await reply(request)) };
    }
}
