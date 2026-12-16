using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using XKOVA.SDK.MemberBff;

namespace MemberWallet.Infrastructure;

public sealed record MemberBinding(string Issuer, string ClientId, string? SubjectDigest = null);
public sealed class Sessions(Vault vault) : RecordStore<StoredMemberSession<MemberBinding>>(vault, "sessions", r => r.ApplicationExpiresAt), IMemberSessionStore<MemberBinding>;
public sealed class Authorizations(Vault vault) : RecordStore<MemberAuthorization<MemberBinding>>(vault, "authorizations", r => r.ExpiresAt), IMemberAuthorizationStore<MemberBinding>;
public sealed class Ceremonies(Vault vault) : RecordStore<MemberCeremony>(vault, "ceremonies", r => r.ExpiresAt), IMemberCeremonyStore;
public sealed class Intents(Vault vault) : RecordStore<StoredMemberActionIntent>(vault, "intents", r => r.RetainUntil), IMemberActionIntentStore;

public static class MemberRecords
{
    /// <summary>Only known SDK variants may be deserialized from an authenticated row.</summary>
    public static JsonSerializerOptions Options()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(MemberAuthorization<MemberBinding>))
                info.PolymorphismOptions = Pair<PendingMemberAuthorization<MemberBinding>, CompletedMemberAuthorization<MemberBinding>>();
            if (info.Type == typeof(MemberCeremony))
                info.PolymorphismOptions = Pair<PendingMemberCeremony, CompletedMemberCeremony>();
            if (info.Type == typeof(MemberCeremonyAuthorization))
                info.PolymorphismOptions = Pair<MemberHostedCeremonyAuthorization, MemberExternalCeremonyAuthorization>();
        });
        return new() { TypeInfoResolver = resolver };
    }
    private static JsonPolymorphismOptions Pair<TFirst, TSecond>() =>
        new() { DerivedTypes = { new(typeof(TFirst), 1), new(typeof(TSecond), 2) } };
}
