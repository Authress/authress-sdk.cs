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
    /// Pins the CURRENT verification behavior against the shared PQC fixtures. Tests prefixed WillChangeInPhase1_ pin behavior that is a defect relative to the pqc-sdk-support spec.
    /// </summary>
    public class PqcCharacterizationVerifyTests
    {
        private const string Es256EnumError = "Error converting value \"ES256\" to type 'Authress.SDK.Alg'";
        private const string MlDsa44EnumError = "Error converting value \"ML-DSA-44\" to type 'Authress.SDK.Alg'";
        private const string UnknownAlgEnumError = "Error converting value \"XYZ-1\" to type 'Authress.SDK.Alg'";

        private static VerificationOutcome AssertRejected(VerificationOutcome outcome, Type exceptionType, string messagePart) {
            outcome.Error.Should().NotBeNull("the token is expected to be rejected");
            outcome.Error.Should().BeOfType(exceptionType);
            outcome.Error.Message.Should().Contain(messagePart);
            outcome.Identity.Should().BeNull();
            return outcome;
        }

        private static void AssertAccepted(VerificationOutcome outcome, string expectedUserId) {
            outcome.Error.Should().BeNull();
            outcome.Identity.Should().NotBeNull();
            outcome.Identity.UserId.Should().Be(expectedUserId);
        }

        public static IEnumerable<object[]> AccountTokensWithIntendedOutcome() {
            yield return new object[] { "expired", typeof(TokenVerificationException), "Unauthorized: Token is expired", 0 };
            yield return new object[] { "wrongIssuer", typeof(TokenVerificationException), "Unauthorized: Invalid Issuer: https://other.example.org", 0 };
        }

        [Theory, MemberData(nameof(AccountTokensWithIntendedOutcome))]
        public async Task AccountToken_IsRejectedBeforeAnyJwksFetch(string tokenName, Type exceptionType, string messagePart, int expectedJwksRequests) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertRejected(outcome, exceptionType, messagePart);
            outcome.RequestedUrls.Count.Should().Be(expectedJwksRequests);
        }

        public static IEnumerable<object[]> AccountTokensRejectedBecauseTheJwksFailsToDeserialize() {
            foreach (var tokenName in new[] {
                "validEdDSA", "validRS512With2048BitKey", "validRS512With4096BitKey", "validRS256With2048BitKey", "validES256", "validEdDSAWithNonStringJwkMembers",
                "tamperedSignature", "tamperedPayload", "unknownKid", "headerAlgDiffersFromJwkAlg", "headerAlgRS256ForRS512Key", "algNoneUnsigned"
            }) {
                yield return new object[] { tokenName, Es256EnumError };
            }
            yield return new object[] { "validMlDsa44", MlDsa44EnumError };
            yield return new object[] { "validEdDSAWithAkpKeyInJwks", MlDsa44EnumError };
            yield return new object[] { "validEdDSAWithUnknownKeyTypeInJwks", UnknownAlgEnumError };
        }

        [Theory, MemberData(nameof(AccountTokensRejectedBecauseTheJwksFailsToDeserialize))]
        public async Task WillChangeInPhase1_AccountToken_IsRejectedWithJsonSerializationExceptionWhenAnyJwkHasAnAlgTheSdkDoesNotKnow(string tokenName, string enumError) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertRejected(outcome, typeof(JsonSerializationException), enumError);
            outcome.RequestedUrls.Should().Equal("https://auth.example.com/.well-known/openid-configuration/jwks");
        }

        [Fact]
        public async Task WillChangeInPhase1_ValidEdDsaTokenWhenJwkHasNoAlg_CrashesWithNullReferenceExceptionInsteadOfVerifying() {
            var outcome = await PqcFixtureHarness.Verify("tokens", "validEdDSAWhenJwkHasNoAlg");

            outcome.Error.Should().BeOfType<NullReferenceException>();
            outcome.Identity.Should().BeNull();
        }

        [Fact]
        public async Task WillChangeInPhase1_ValidRs512TokenWhenJwkHasNoAlg_IsAcceptedBecauseTheMissingAlgFallsIntoTheRsaBranch() {
            var outcome = await PqcFixtureHarness.Verify("tokens", "validRS512WhenJwkHasNoAlg");

            AssertAccepted(outcome, "user_fixture");
        }

        [Fact]
        public async Task ServiceClientToken_ValidEdDsa_IsAcceptedWithTheServiceClientJwks() {
            var token = PqcFixtureHarness.TokenOf("serviceClientTokens", "validEdDSA");

            var outcome = await PqcFixtureHarness.Verify("serviceClientTokens", "validEdDSA");

            AssertAccepted(outcome, PqcFixtureHarness.SubOf(token));
            outcome.Identity.UserId.Should().Be("sc_fixture");
            outcome.RequestedUrls.Should().Equal("https://auth.example.com/v1/clients/sc_fixture/.well-known/openid-configuration/jwks");
        }

        [Fact]
        public async Task ServiceClientToken_SubDoesNotMatchIssuerClientId_IsRejectedBeforeAnyJwksFetch() {
            var outcome = await PqcFixtureHarness.Verify("serviceClientTokens", "subDoesNotMatchIssuerClientId");

            AssertRejected(outcome, typeof(TokenVerificationException), "Unauthorized: Invalid Sub found for service client token: sc_other");
            outcome.RequestedUrls.Should().BeEmpty();
        }

        // The fixture JWKS variants all carry a key whose alg the closed Alg enum cannot parse, so the tests below serve the same JWKS with those keys removed, to pin what the verifier does once deserialization succeeds.
        [Theory]
        [InlineData("validEdDSA", "jwksAllWithAlg")]
        [InlineData("validEdDSAWithAkpKeyInJwks", "jwksWithMlDsa44AndEdDSA")]
        [InlineData("validEdDSAWithUnknownKeyTypeInJwks", "jwksWithUnknownKeyType")]
        [InlineData("validEdDSAWithNonStringJwkMembers", "jwksWithNonStringMembers")]
        public async Task AccountToken_ValidEdDsa_IsAcceptedWhenJwksKeysWithUnknownAlgAreRemoved(string tokenName, string expectedJwksVariant) {
            var token = PqcFixtureHarness.TokenOf("tokens", tokenName);
            ((string)PqcFixtureHarness.Fixtures["tokens"][tokenName]["jwks"]).Should().Be(expectedJwksVariant);

            var outcome = await PqcFixtureHarness.VerifyTokenWithoutKeysOfUnknownAlg("tokens", tokenName);

            AssertAccepted(outcome, PqcFixtureHarness.SubOf(token));
        }

        [Fact]
        public async Task AccountToken_NonStringJwkMembersDoNotBreakVerificationOfTheMatchingEdDsaKey() {
            var jwks = (JObject)PqcFixtureHarness.Fixtures["jwks"]["jwksWithNonStringMembers"].DeepClone();
            var edKey = jwks["keys"].Single(key => (string)key["kid"] == "ed-1");
            edKey["key_ops"].Type.Should().Be(JTokenType.Array);
            edKey["ext"].Type.Should().Be(JTokenType.Boolean);
            var onlyEdKeyJwks = new JObject { ["keys"] = new JArray(edKey) }.ToString(Formatting.None);

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(PqcFixtureHarness.TokenOf("tokens", "validEdDSAWithNonStringJwkMembers"), onlyEdKeyJwks, PqcFixtureHarness.CustomDomain);

            AssertAccepted(outcome, "user_fixture");
        }

        [Theory]
        [InlineData("tamperedSignature", "Unauthorized: Token Signature is not valid.")]
        [InlineData("tamperedPayload", "Unauthorized: Token Signature is not valid.")]
        [InlineData("algNoneUnsigned", "Unauthorized: Token Signature is not valid.")]
        [InlineData("unknownKid", "No matching public key found for token")]
        public async Task AccountToken_IsRejectedWhenJwksKeysWithUnknownAlgAreRemoved(string tokenName, string messagePart) {
            var outcome = await PqcFixtureHarness.VerifyTokenWithoutKeysOfUnknownAlg("tokens", tokenName);

            AssertRejected(outcome, typeof(TokenVerificationException), messagePart);
        }

        [Fact]
        public async Task WillChangeInPhase1_HeaderAlgRs512ForAnEd25519Key_IsAcceptedBecauseTheHeaderAlgIsNeverComparedToTheJwkAlg() {
            var outcome = await PqcFixtureHarness.VerifyTokenWithoutKeysOfUnknownAlg("tokens", "headerAlgDiffersFromJwkAlg");

            AssertAccepted(outcome, "user_fixture");
        }

        [Theory]
        [InlineData("validRS512With2048BitKey")]
        [InlineData("validRS512With4096BitKey")]
        [InlineData("validRS256With2048BitKey")]
        [InlineData("validRS512WhenJwkHasNoAlg")]
        public async Task FixtureRsaToken_WithAnExpBeyondYear2038_IsAcceptedOnceTheJwksKeysWithUnknownAlgAreRemoved(string tokenName) {
            var outcome = await PqcFixtureHarness.VerifyTokenWithoutKeysOfUnknownAlg("tokens", tokenName);

            AssertAccepted(outcome, "user_fixture");
        }

        [Fact]
        public async Task HeaderAlgRs256ForAnRs512SignedToken_IsRejectedBecauseTheSha512SignatureFailsSha256Verification() {
            var outcome = await PqcFixtureHarness.VerifyTokenWithoutKeysOfUnknownAlg("tokens", "headerAlgRS256ForRS512Key");

            AssertRejected(outcome, typeof(TokenVerificationException), "IDX10503: Signature validation failed.");
        }

        [Theory]
        [InlineData("validES256")]
        [InlineData("validMlDsa44")]
        public async Task WillChangeInPhase1_UnsupportedAlgorithmToken_IsRejectedAsMissingKeyOnceTheUnknownKeyIsDroppedFromTheJwks(string tokenName) {
            var outcome = await PqcFixtureHarness.VerifyTokenWithoutKeysOfUnknownAlg("tokens", tokenName);

            AssertRejected(outcome, typeof(TokenVerificationException), "No matching public key found for token");
        }

        [Theory]
        [InlineData("validES384", "Error converting value \"ES384\" to type 'Authress.SDK.Alg'")]
        [InlineData("validES512", "Error converting value \"ES384\" to type 'Authress.SDK.Alg'")]
        [InlineData("validMlDsa65", "Error converting value \"ML-DSA-65\" to type 'Authress.SDK.Alg'")]
        [InlineData("validMlDsa87", "Error converting value \"ML-DSA-87\" to type 'Authress.SDK.Alg'")]
        public async Task WillChangeInPhase1_NewAlgorithmToken_IsRejectedWithJsonSerializationExceptionBecauseTheAlgEnumIsClosed(string tokenName, string enumError) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertRejected(outcome, typeof(JsonSerializationException), enumError);
        }

        [Theory]
        [InlineData("validES384WhenJwkHasNoAlg")]
        [InlineData("validES512WhenJwkHasNoAlg")]
        public async Task WillChangeInPhase1_EcTokenWhenJwkHasNoAlg_CrashesWithNullReferenceExceptionInsteadOfDefaultingFromTheCurve(string tokenName) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            outcome.Error.Should().BeOfType<NullReferenceException>();
            outcome.Identity.Should().BeNull();
        }

        [Theory]
        [InlineData("validRS512With3072BitKey")]
        [InlineData("validRS512With8192BitKey")]
        [InlineData("validRS256With3072BitKey")]
        public async Task RsaToken_WithinTheKeySizeBounds_IsAccepted(string tokenName) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertAccepted(outcome, "user_fixture");
        }

        [Theory]
        [InlineData("validRS512With1024BitKey")]
        [InlineData("validRS512With8200BitKey")]
        public async Task WillChangeInPhase2_RsaToken_OutsideTheKeySizeBounds_IsAccepted(string tokenName) {
            var outcome = await PqcFixtureHarness.Verify("tokens", tokenName);

            AssertAccepted(outcome, "user_fixture");
        }

        // The key below is the static RSA key already used by VerifyTokenTests.
        private const string StaticRsaPrivateKeyBase64 = "MIIEvAIBADANBgkqhkiG9w0BAQEFAASCBKYwggSiAgEAAoIBAQDClKx0rcN5hgtLrCrUtpeErBu8wAQIU0Rc3mnb5Kcg4wn6EGvPhyhCTVVpDtBdFyKXmg3hwhI57yON2jeikHsr3pFm6AbgTs4lHlwFJxEIrQYOvD5wxGeiy5boOTCIWl27OtohJOYiRqHvoVzltcOFgESTvTXID0tIDJMnyADfrUyXD2tavHoqaifhGN9eT9ObsnGo7OaIiSspvgm/Sz8zVBumv8DMDM9FMlOPqeXFFhy1ADEQ4LQh6ZuJ7hs78aVBjq7vQmlWYsWu1yIlC4Qufhhnt5/lAsVTHp2YmEqZHWpqrBaus1kXmhG/YZMvzRLfLkv1vi26z/MJoemA3E5tAgMBAAECgf9i5Tk1/QO/0ZWDZlUwAeOAs7Mfe9V5lEz2Q6BnKIQO/puwmigC70v1fh58ZBDrnH9PsQ5RhykNyPegYU581yxOvMqSt0+Bjxe3LqWKylYeAUcYtiupGUEe1Al8INrVidKCokm7VJcummYzsJt1JPKd+SThrCwMcP9X9oCOmm/XPq+o5HjzovxN9MxJLhsZH6oBqcMD/nBf0aLPYPMRRM/6CxvWHQdMYGHhUdfUtRHR977ZwPJEOTe0p8Z+zNM/yZ3oSaLyu8928kpeFWQWkNEOj71DLpFkOtPRMeXIxlaL7wIEAas2oeBTmdkpJuRQG9sjsBLJVaBnoCzBcXqY6vECgYEA/4njaT2SfBs4URqVFyBPTc9a/gCipOegzLFP1+T+Ng5qbmlGxpTmqdqFpPa/N3BmzrLs/PHJcDc5hAD8B6ChsSPozRLtathFr7YT/SJi2GLBikRj/+UwsO5pWNLUkKUqA80G1G2rRaj1PoXhOm9sB4E9bm/pghFUYCwUrFEqhHECgYEAwu6cNZNnBO1enyoBsT9LWnr8MeLP9Seqr2vWGKY5awliEDW/LebvryEfEumTMDjMPa+1nBdsWMJ4O+fdGaLIGet8TKBD8Lt+00N2ZRvJAmS6DLfZkhUOawzi51tQYuJhHdQJavXOzAMOjDytAQr23m5D+ffb/wi5Qm5VdrNod70CgYEA20LMT1vWmgidHPIrJQnDIieekr2m0MoyrhAiS0QgX++koRJR+UiAVxO6gp552i7m98qNEEjCqDeqcTqLBlxtANqoAXaRIpFp0efwZM4hdDvghyxBhat5SQd4ew+D9ozRbSt6BcIIKKBdtgUYCZTbY+Ef/eemu8T02gRYxLZsPfECgYAZHNpdAJdmCBqHkMbVCd1wU6XH23uFDs4reU4EsO12v6e1hOcTR8wbGL5DFnpS3Q5a6BcSe+YGbU9GEHHoipMS28aQrJj0G4OUPf2zuuejekyJtOm/qxzHZ8qXmaj6hEWUrStlbzNsDvzBzlNPbhUtxLDXNDpQWdRcHZC/EQ/lVQKBgQD8aQs5tYZ0Zt6zLAw8J43M4vGsTTEL9YziSRfVdRYMr1yAPMoVQxujjY4+hYm9//BK2Kfq2yxTYpN+ShoJJWY4GGrJt5ZGsbIgJpdBP7UzMbZXg7CvwsKtPnKk7iuNPUxF7B856zOwHwbsPYNAJB3snerTLIy2/00oOXIVGYAJEw==";
        private const long ExpInYear2037 = 2145916800;

        private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static (string token, string jwksJson) SignWithStaticRsaKey(string headerAlg, string jwkAlg, HashAlgorithmName hash, string kid) {
            using var rsa = RSA.Create();
            rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(StaticRsaPrivateKeyBase64), out _);
            var header = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { alg = headerAlg, kid, typ = "at+jwt" })));
            var payload = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { iss = "https://auth.example.com", sub = "user_fixture", exp = ExpInYear2037, iat = 1767225600 })));
            var signature = rsa.SignData(Encoding.UTF8.GetBytes($"{header}.{payload}"), hash, RSASignaturePadding.Pkcs1);
            var publicParameters = rsa.ExportParameters(false);
            var jwks = new JObject { ["keys"] = new JArray(new JObject {
                ["kty"] = "RSA", ["alg"] = jwkAlg, ["kid"] = kid, ["use"] = "sig",
                ["n"] = Base64Url(publicParameters.Modulus), ["e"] = Base64Url(publicParameters.Exponent)
            }) };
            return ($"{header}.{payload}.{Base64Url(signature)}", jwks.ToString(Formatting.None));
        }

        [Fact]
        public async Task Rs512Token_SignedWithRsaSha512_IsAccepted() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS512", "RS512", HashAlgorithmName.SHA512, "rs512-static");

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain);

            AssertAccepted(outcome, "user_fixture");
        }

        [Fact]
        public async Task Rs256Token_SignedWithRsaSha256_IsAccepted() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS256", "RS256", HashAlgorithmName.SHA256, "rs256-static");

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain);

            AssertAccepted(outcome, "user_fixture");
        }

        [Fact]
        public async Task WillChangeInPhase1_Rs256HeaderSignedWithSha256IsAcceptedForAJwkDeclaringRs512() {
            var (token, jwksJson) = SignWithStaticRsaKey("RS256", "RS512", HashAlgorithmName.SHA256, "rs-mismatch-static");

            var outcome = await PqcFixtureHarness.VerifyTokenWithJwksJson(token, jwksJson, PqcFixtureHarness.CustomDomain);

            AssertAccepted(outcome, "user_fixture");
        }

    }
}
