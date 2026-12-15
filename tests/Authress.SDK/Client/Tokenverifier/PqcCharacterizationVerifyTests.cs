using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Authress.SDK.UnitTests.TokenVerifier
{
    /// <summary>
    /// Pins the verification behavior against the shared PQC fixtures. Tests prefixed WillChangeInPhaseN_ pin behavior that a later phase of the pqc-sdk-support spec changes.
    /// </summary>
    public class PqcCharacterizationVerifyTests
    {
        private const string InvalidSignature = "Unauthorized: Token Signature is not valid.";

        private static void AssertRejected(VerificationOutcome outcome, Type exceptionType, string message) {
            outcome.Error.Should().NotBeNull("the token is expected to be rejected");
            outcome.Error.Should().BeOfType(exceptionType);
            outcome.Error.Message.Should().Be(message);
            outcome.Identity.Should().BeNull();
        }

        private static void AssertUnsupported(VerificationOutcome outcome, string algorithm, string keyType) {
            AssertRejected(outcome, typeof(UnsupportedAlgorithmException), $"Unauthorized: Unsupported algorithm '{algorithm ?? "(none)"}' for key type '{keyType}'");
            ((UnsupportedAlgorithmException)outcome.Error).Algorithm.Should().Be(algorithm);
        }

        private static void AssertAccepted(VerificationOutcome outcome, string expectedUserId) {
            outcome.Error.Should().BeNull();
            outcome.Identity.Should().NotBeNull();
            outcome.Identity.UserId.Should().Be(expectedUserId);
        }

        private static readonly string[] AcceptedTokens = {
            "validEdDSA", "validRS512With2048BitKey", "validRS512With4096BitKey", "validRS256With2048BitKey",
            "validEdDSAWhenJwkHasNoAlg", "validRS512WhenJwkHasNoAlg",
            "validEdDSAWithAkpKeyInJwks", "validEdDSAWithUnknownKeyTypeInJwks", "validEdDSAWithNonStringJwkMembers",
            "headerAlgDiffersFromJwkAlg", "headerAlgRS256ForRS512Key",
            "validRS512With3072BitKey", "validRS512With8192BitKey", "validRS256With3072BitKey",
            "validES384", "validES512", "validES384WhenJwkHasNoAlg", "validES512WhenJwkHasNoAlg"
        };
        private static readonly string[] RejectedOutsideTheRsaKeySizeBounds = { "validRS512With1024BitKey", "validRS512With8200BitKey" };
        private static readonly string[] InvalidSignatureTokens = { "tamperedSignature", "tamperedPayload", "algNoneUnsigned" };
        private static readonly (string token, string algorithm, string keyType)[] UnsupportedUntilPhase4MlDsaSupport = {
            ("validMlDsa44", "ML-DSA-44", "AKP"), ("validMlDsa65", "ML-DSA-65", "AKP"), ("validMlDsa87", "ML-DSA-87", "AKP")
        };

        [Fact]
        public void EveryFixtureTokenHasAnExpectedOutcome() {
            var pinned = AcceptedTokens.Concat(RejectedOutsideTheRsaKeySizeBounds).Concat(InvalidSignatureTokens)
                .Concat(UnsupportedUntilPhase4MlDsaSupport.Select(c => c.token))
                .Concat(new[] { "validES256", "unknownKid", "expired", "wrongIssuer" });

            pinned.Should().BeEquivalentTo(((JObject)PqcFixtureHarness.Fixtures["tokens"]).Properties().Select(p => p.Name));
        }

        public static IEnumerable<object[]> AcceptedTokenNames() => AcceptedTokens.Select(name => new object[] { name });

        [Theory, MemberData(nameof(AcceptedTokenNames))]
        public async Task AccountToken_SignedByASupportedKey_IsAcceptedWhateverElseTheJwksContains(string tokenName) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertAccepted(outcome, "user_fixture");
            outcome.RequestedUrls.Should().Equal("https://auth.example.com/.well-known/openid-configuration/jwks");
        }

        [Theory]
        [InlineData("validRS512With1024BitKey", 1024)]
        [InlineData("validRS512With8200BitKey", 8200)]
        public async Task RsaToken_OutsideTheKeySizeBounds_IsRejected(string tokenName, int modulusBits) {
            AssertRejected(await PqcFixtureHarness.Verify("tokens", tokenName), typeof(TokenVerificationException), $"Unauthorized: RSA key size {modulusBits} bits is outside 2048 to 8192");
        }

        [Theory]
        [InlineData("tamperedSignature")]
        [InlineData("tamperedPayload")]
        [InlineData("algNoneUnsigned")]
        public async Task AccountToken_WithASignatureThatDoesNotVerify_IsRejected(string tokenName) {
            AssertRejected(await PqcFixtureHarness.Verify("tokens", tokenName), typeof(TokenVerificationException), InvalidSignature);
        }

        [Fact]
        public async Task AccountToken_WithAKidMissingFromTheJwks_IsRejected() {
            AssertRejected(await PqcFixtureHarness.Verify("tokens", "unknownKid"), typeof(TokenVerificationException), "No matching public key found for token");
        }

        [Fact]
        public async Task Es256Token_IsRejectedAsUnsupportedBecauseP256IsNotVerified() {
            AssertUnsupported(await PqcFixtureHarness.Verify("tokens", "validES256"), "ES256", "EC");
        }

        [Fact]
        public async Task EcKeyWhoseDeclaredAlgDoesNotMatchItsCurve_IsRejectedAsUnsupported() {
            var es384Key = (JObject)((JArray)PqcFixtureHarness.Fixtures["jwks"]["jwksEcWithAlg"]["keys"]).Single(key => (string)key["kid"] == "es384-1").DeepClone();
            es384Key["alg"] = "ES512";
            var jwks = new JObject { ["keys"] = new JArray(es384Key) }.ToString(Formatting.None);

            AssertUnsupported(await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validES384"), jwks, PqcFixtureHarness.CustomDomain), "ES512", "EC");
        }

        [Fact]
        public async Task P256KeyWithoutAnAlg_IsRejectedAsUnsupportedBecauseP256HasNoDefault() {
            var es256Key = (JObject)((JArray)PqcFixtureHarness.Fixtures["jwks"]["jwksAllWithAlg"]["keys"]).Single(key => (string)key["kid"] == "es256-1").DeepClone();
            es256Key.Remove("alg");
            var jwks = new JObject { ["keys"] = new JArray(es256Key) }.ToString(Formatting.None);

            AssertUnsupported(await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validES256"), jwks, PqcFixtureHarness.CustomDomain), null, "EC");
        }

        [Fact]
        public async Task Es384Token_WithATamperedSignature_IsRejected() {
            var token = PqcFixtureHarness.TokenOf("tokens", "validES384");
            var parts = token.Split('.');
            var tampered = $"{parts[0]}.{parts[1]}.{(parts[2][0] == 'A' ? 'B' : 'A')}{parts[2].Substring(1)}";
            var jwks = PqcFixtureHarness.Fixtures["jwks"]["jwksEcWithAlg"].ToString(Formatting.None);

            AssertRejected(await PqcFixtureHarness.VerifyTokenWithJwksJson(tampered, jwks, PqcFixtureHarness.CustomDomain), typeof(TokenVerificationException), InvalidSignature);
        }

        [Theory]
        [InlineData("validMlDsa44", "ML-DSA-44")]
        [InlineData("validMlDsa65", "ML-DSA-65")]
        [InlineData("validMlDsa87", "ML-DSA-87")]
        public async Task WillChangeInPhase4_MlDsaTokens_AreRejectedAsUnsupported(string tokenName, string algorithm) {
            AssertUnsupported(await PqcFixtureHarness.Verify("tokens", tokenName), algorithm, "AKP");
        }

        [Theory]
        [InlineData("expired", "Unauthorized: Token is expired")]
        [InlineData("wrongIssuer", "Unauthorized: Invalid Issuer: https://other.example.org")]
        public async Task AccountToken_IsRejectedBeforeAnyJwksFetch(string tokenName, string message) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertRejected(outcome, typeof(TokenVerificationException), message);
            outcome.RequestedUrls.Should().BeEmpty();
        }

        [Fact]
        public async Task ServiceClientToken_ValidEdDsa_IsAcceptedWithTheServiceClientJwks() {
            var outcome = await PqcFixtureHarness.Verify("serviceClientTokens", "validEdDSA");

            AssertAccepted(outcome, "sc_fixture");
            outcome.RequestedUrls.Should().Equal("https://auth.example.com/v1/clients/sc_fixture/.well-known/openid-configuration/jwks");
        }

        [Fact]
        public async Task ServiceClientToken_SubDoesNotMatchIssuerClientId_IsRejectedBeforeAnyJwksFetch() {
            var outcome = await PqcFixtureHarness.Verify("serviceClientTokens", "subDoesNotMatchIssuerClientId");

            AssertRejected(outcome, typeof(TokenVerificationException), "Unauthorized: Invalid Sub found for service client token: sc_other");
            outcome.RequestedUrls.Should().BeEmpty();
        }

        [Fact]
        public async Task JwksEntriesThatAreNotObjectsOrHaveANonStringKid_AreIgnored() {
            var jwks = (JObject)PqcFixtureHarness.Fixtures["jwks"]["jwksAllWithAlg"].DeepClone();
            var keys = (JArray)jwks["keys"];
            keys.Insert(0, new JValue("not-a-key"));
            keys.Insert(0, new JObject { ["kid"] = new JArray("ed-1"), ["kty"] = "OKP" });
            keys.Insert(0, JValue.CreateNull());

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validEdDSA"), jwks.ToString(Formatting.None), PqcFixtureHarness.CustomDomain);

            AssertAccepted(outcome, "user_fixture");
        }

        [Fact]
        public async Task MatchingKeyWithAnUnknownKeyTypeAndNoAlg_IsRejectedAsUnsupported() {
            var jwks = new JObject { ["keys"] = new JArray(new JObject { ["kid"] = "ed-1", ["kty"] = "XYZ" }) }.ToString(Formatting.None);

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validEdDSA"), jwks, PqcFixtureHarness.CustomDomain);

            AssertUnsupported(outcome, null, "XYZ");
        }

        [Fact]
        public async Task MatchingKeyDeclaringAnRsaAlgorithmOnAnEd25519Key_IsRejectedAsUnsupported() {
            var edKey = (JObject)((JArray)PqcFixtureHarness.Fixtures["jwks"]["jwksAllWithAlg"]["keys"]).Single(key => (string)key["kid"] == "ed-1").DeepClone();
            edKey["alg"] = "RS512";
            var jwks = new JObject { ["keys"] = new JArray(edKey) }.ToString(Formatting.None);

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validEdDSA"), jwks, PqcFixtureHarness.CustomDomain);

            AssertUnsupported(outcome, "RS512", "OKP");
        }

        [Fact]
        public async Task JwksBodyThatIsNotJson_IsRejectedAsUnauthorized() {
            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validEdDSA"), "<html>", PqcFixtureHarness.CustomDomain);

            AssertRejected(outcome, typeof(TokenVerificationException), "Unauthorized: The JWKS could not be read");
        }

        [Theory]
        [InlineData("not-a-jwt")]
        [InlineData("a.b")]
        [InlineData("!!!.!!!.!!!")]
        public async Task MalformedToken_IsRejectedAsUnauthorized(string token) {
            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(token, "{}", PqcFixtureHarness.CustomDomain);

            AssertRejected(outcome, typeof(TokenVerificationException), "Unauthorized: Invalid token");
        }

        // The key below is the static RSA key already used by VerifyTokenTests.
        private const string StaticRsaPrivateKeyBase64 = "MIIEvAIBADANBgkqhkiG9w0BAQEFAASCBKYwggSiAgEAAoIBAQDClKx0rcN5hgtLrCrUtpeErBu8wAQIU0Rc3mnb5Kcg4wn6EGvPhyhCTVVpDtBdFyKXmg3hwhI57yON2jeikHsr3pFm6AbgTs4lHlwFJxEIrQYOvD5wxGeiy5boOTCIWl27OtohJOYiRqHvoVzltcOFgESTvTXID0tIDJMnyADfrUyXD2tavHoqaifhGN9eT9ObsnGo7OaIiSspvgm/Sz8zVBumv8DMDM9FMlOPqeXFFhy1ADEQ4LQh6ZuJ7hs78aVBjq7vQmlWYsWu1yIlC4Qufhhnt5/lAsVTHp2YmEqZHWpqrBaus1kXmhG/YZMvzRLfLkv1vi26z/MJoemA3E5tAgMBAAECgf9i5Tk1/QO/0ZWDZlUwAeOAs7Mfe9V5lEz2Q6BnKIQO/puwmigC70v1fh58ZBDrnH9PsQ5RhykNyPegYU581yxOvMqSt0+Bjxe3LqWKylYeAUcYtiupGUEe1Al8INrVidKCokm7VJcummYzsJt1JPKd+SThrCwMcP9X9oCOmm/XPq+o5HjzovxN9MxJLhsZH6oBqcMD/nBf0aLPYPMRRM/6CxvWHQdMYGHhUdfUtRHR977ZwPJEOTe0p8Z+zNM/yZ3oSaLyu8928kpeFWQWkNEOj71DLpFkOtPRMeXIxlaL7wIEAas2oeBTmdkpJuRQG9sjsBLJVaBnoCzBcXqY6vECgYEA/4njaT2SfBs4URqVFyBPTc9a/gCipOegzLFP1+T+Ng5qbmlGxpTmqdqFpPa/N3BmzrLs/PHJcDc5hAD8B6ChsSPozRLtathFr7YT/SJi2GLBikRj/+UwsO5pWNLUkKUqA80G1G2rRaj1PoXhOm9sB4E9bm/pghFUYCwUrFEqhHECgYEAwu6cNZNnBO1enyoBsT9LWnr8MeLP9Seqr2vWGKY5awliEDW/LebvryEfEumTMDjMPa+1nBdsWMJ4O+fdGaLIGet8TKBD8Lt+00N2ZRvJAmS6DLfZkhUOawzi51tQYuJhHdQJavXOzAMOjDytAQr23m5D+ffb/wi5Qm5VdrNod70CgYEA20LMT1vWmgidHPIrJQnDIieekr2m0MoyrhAiS0QgX++koRJR+UiAVxO6gp552i7m98qNEEjCqDeqcTqLBlxtANqoAXaRIpFp0efwZM4hdDvghyxBhat5SQd4ew+D9ozRbSt6BcIIKKBdtgUYCZTbY+Ef/eemu8T02gRYxLZsPfECgYAZHNpdAJdmCBqHkMbVCd1wU6XH23uFDs4reU4EsO12v6e1hOcTR8wbGL5DFnpS3Q5a6BcSe+YGbU9GEHHoipMS28aQrJj0G4OUPf2zuuejekyJtOm/qxzHZ8qXmaj6hEWUrStlbzNsDvzBzlNPbhUtxLDXNDpQWdRcHZC/EQ/lVQKBgQD8aQs5tYZ0Zt6zLAw8J43M4vGsTTEL9YziSRfVdRYMr1yAPMoVQxujjY4+hYm9//BK2Kfq2yxTYpN+ShoJJWY4GGrJt5ZGsbIgJpdBP7UzMbZXg7CvwsKtPnKk7iuNPUxF7B856zOwHwbsPYNAJB3snerTLIy2/00oOXIVGYAJEw==";
        private const long ExpInYear2037 = 2145916800;
        private const long NotBeforeInYear2036 = 2082758400;

        private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static (string token, string jwksJson) SignWithStaticRsaKey(string headerAlg, string jwkAlg, HashAlgorithmName hash, string kid, long? notBefore = null) {
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(StaticRsaPrivateKeyBase64), out _);
            var header = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { alg = headerAlg, kid, typ = "at+jwt" })));
            var claims = new JObject { ["iss"] = "https://auth.example.com", ["sub"] = "user_fixture", ["exp"] = ExpInYear2037, ["iat"] = 1767225600 };
            if (notBefore.HasValue) {
                claims["nbf"] = notBefore.Value;
            }
            var payload = Base64Url(Encoding.UTF8.GetBytes(claims.ToString(Formatting.None)));
            var signature = rsa.SignData(Encoding.UTF8.GetBytes($"{header}.{payload}"), hash, RSASignaturePadding.Pkcs1);
            var publicParameters = rsa.ExportParameters(false);
            var jwk = new JObject { ["kty"] = "RSA", ["kid"] = kid, ["use"] = "sig", ["n"] = Base64Url(publicParameters.Modulus), ["e"] = Base64Url(publicParameters.Exponent) };
            if (jwkAlg != null) {
                jwk["alg"] = jwkAlg;
            }
            return ($"{header}.{payload}.{Base64Url(signature)}", new JObject { ["keys"] = new JArray(jwk) }.ToString(Formatting.None));
        }

        [Fact]
        public async Task Rs512Token_SignedWithRsaSha512_IsAccepted() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS512", "RS512", HashAlgorithmName.SHA512, "rs512-static");

            AssertAccepted(await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain), "user_fixture");
        }

        [Fact]
        public async Task Rs256Token_SignedWithRsaSha256_IsAccepted() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS256", "RS256", HashAlgorithmName.SHA256, "rs256-static");

            AssertAccepted(await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain), "user_fixture");
        }

        [Fact]
        public async Task Rs256HeaderSignedWithSha256_IsRejectedForAJwkDeclaringRs512BecauseOnlyTheJwkSelectsTheAlgorithm() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS256", "RS512", HashAlgorithmName.SHA256, "rs-mismatch-static");

            AssertRejected(await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain), typeof(TokenVerificationException), InvalidSignature);
        }

        [Fact]
        public async Task Rs256Token_IsRejectedForAnRsaJwkWithoutAlgBecauseTheRsaDefaultIsRs512() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS256", null, HashAlgorithmName.SHA256, "rs-no-alg-static");

            AssertRejected(await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain), typeof(TokenVerificationException), InvalidSignature);
        }

        [Fact]
        public async Task Token_WhoseNotBeforeIsInTheFuture_IsRejected() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS512", "RS512", HashAlgorithmName.SHA512, "rs512-nbf-static", NotBeforeInYear2036);

            AssertRejected(await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain), typeof(TokenVerificationException), "Unauthorized: Token is not yet valid");
        }
    }
}
