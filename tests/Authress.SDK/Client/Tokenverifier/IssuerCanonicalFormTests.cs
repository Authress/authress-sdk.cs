using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Authress.SDK.Client;
using FluentAssertions;
using Moq;
using Moq.Protected;
using Newtonsoft.Json;
using NSec.Cryptography;
using Xunit;

namespace Authress.SDK.UnitTests.TokenVerifier
{
    public class IssuerCanonicalFormTests
    {
        private const string ClientId = "client_abc";
        private const string CustomDomain = "https://unit-test-customdomain.authress.io";
        // Sets the client_id claim to the same value as the sub claim
        private const string SubjectClaim = "<sub>";

        private static readonly Key signingKey = Key.Create(SignatureAlgorithm.Ed25519);

        private static string Base64Url(byte[] bytes) {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static string SignToken(string issuer, string subject, string clientId, string keyId) {
            var header = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { alg = "EdDSA", kid = keyId })));
            var claims = new Dictionary<string, object> { { "iss", issuer }, { "sub", subject }, { "exp", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() } };
            if (clientId != null) {
                claims["client_id"] = clientId;
            }
            var payload = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(claims)));
            var signature = SignatureAlgorithm.Ed25519.Sign(signingKey, Encoding.UTF8.GetBytes($"{header}.{payload}"));
            return $"{header}.{payload}.{Base64Url(signature)}";
        }

        private static async Task<(string, List<Uri>)> VerifyOutcome(string issuerPath, string subject, string userinfo = "", string clientIdClaim = SubjectClaim) {
            var keyId = Guid.NewGuid().ToString();
            var jwkResponse = new JwkResponse { Keys = new List<Jwk> { new Jwk {
                Alg = Alg.EdDSA, kid = keyId, x = Base64Url(signingKey.PublicKey.Export(KeyBlobFormat.RawPublicKey))
            } } };
            var fetchedUris = new List<Uri>();

            var mockHttpClient = new Mock<HttpClientHandler>(MockBehavior.Strict);
            mockHttpClient.Protected().Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .Returns((HttpRequestMessage request, CancellationToken _) => {
                    fetchedUris.Add(request.RequestUri);
                    return Task.FromResult(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = jwkResponse.ToHttpContent() });
                });
            var mockFactory = new Mock<IHttpClientHandlerFactory>(MockBehavior.Strict);
            mockFactory.Setup(factory => factory.Create()).Returns(mockHttpClient.Object);

            var tokenVerifier = new SDK.TokenVerifier(CustomDomain, new HttpClientProvider(null, null, mockFactory.Object));
            try {
                await tokenVerifier.VerifyToken(SignToken($"{CustomDomain.Replace("://", $"://{userinfo}")}{issuerPath}", subject, clientIdClaim == SubjectClaim ? subject : clientIdClaim, keyId));
                return ("accepted", fetchedUris);
            } catch (Exception) {
                return ("rejected", fetchedUris);
            }
        }

        public static IEnumerable<object[]> Cases() {
            yield return new object[] { "issuer with no path", "", "user_alice", SubjectClaim, "accepted" };
            yield return new object[] { "issuer with only a trailing slash", "/", "user_alice", SubjectClaim, "accepted" };
            yield return new object[] { "service client token with its own sub", $"/v1/clients/{ClientId}", ClientId, SubjectClaim, "accepted" };
            yield return new object[] { "service client with trailing slash and its own sub", $"/v1/clients/{ClientId}/", ClientId, SubjectClaim, "accepted" };
            yield return new object[] { "service client with trailing parts after the client id and its own sub", $"/v1/clients/{ClientId}/extra", ClientId, SubjectClaim, "accepted" };
            yield return new object[] { "service client token claiming another sub", $"/v1/clients/{ClientId}", "user_alice", ClientId, "rejected" };
            yield return new object[] { "service client token claiming another sub and client_id", $"/v1/clients/{ClientId}", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "service client token with a different client_id", $"/v1/clients/{ClientId}", ClientId, "client_other", "rejected" };
            yield return new object[] { "service client token without a client_id", $"/v1/clients/{ClientId}", ClientId, null, "rejected" };
            yield return new object[] { "service client with trailing parts claiming another sub", $"/v1/clients/{ClientId}/extra", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "uppercase version segment", $"/V1/clients/{ClientId}", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "uppercase clients segment", $"/v1/Clients/{ClientId}", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "other version segment", $"/v10/clients/{ClientId}", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "issuer with an arbitrary non-client path", "/tenant/custom", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "client path nested below another prefix", $"/tenant/v1/clients/{ClientId}", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "empty client id", "/v1/clients/", "", SubjectClaim, "rejected" };
            yield return new object[] { "empty client id followed by more path", $"/v1/clients//{ClientId}", ClientId, SubjectClaim, "rejected" };
            yield return new object[] { "dot segment as the client id", "/v1/clients/.", ".", SubjectClaim, "rejected" };
            yield return new object[] { "parent segment as the client id", "/v1/clients/..", "..", SubjectClaim, "rejected" };
            yield return new object[] { "double slash before the client path", $"//v1/clients/{ClientId}", ClientId, SubjectClaim, "rejected" };
            yield return new object[] { "double trailing slash on the top level issuer", "//", "user_alice", SubjectClaim, "rejected" };
            yield return new object[] { "query appended to the top level issuer", "?", "user_alice", SubjectClaim, "rejected" };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public async Task IssuerCanonicalForm(string label, string issuerPath, string subject, string clientIdClaim, string expected) {
            label.Should().NotBeEmpty();
            var (outcome, fetchedUris) = await VerifyOutcome(issuerPath, subject, "", clientIdClaim);
            outcome.Should().Be(expected);
            if (expected == "rejected") {
                fetchedUris.Should().BeEmpty();
            }
        }

        [Fact]
        public async Task IssuerWithUserinfoIsRejectedWithoutFetchingKeys() {
            var (outcome, fetchedUris) = await VerifyOutcome($"/v1/clients/{ClientId}", ClientId, "user@");
            outcome.Should().Be("rejected");
            fetchedUris.Should().BeEmpty();
        }

        [Fact]
        public async Task JwksIsFetchedFromTheTopLevelIssuerForATopLevelIssuer() {
            var (outcome, fetchedUris) = await VerifyOutcome("/", "user_alice");
            outcome.Should().Be("accepted");
            fetchedUris.Should().ContainSingle().Which.AbsolutePath.Should().Be("/.well-known/openid-configuration/jwks");
        }

        [Fact]
        public async Task JwksIsFetchedFromTheClientPathAndNeverFromTrailingPartsOfTheIssuer() {
            var (outcome, fetchedUris) = await VerifyOutcome($"/v1/clients/{ClientId}/extra/", ClientId);
            outcome.Should().Be("accepted");
            fetchedUris.Should().ContainSingle().Which.AbsolutePath.Should().Be($"/v1/clients/{ClientId}/.well-known/openid-configuration/jwks");
        }

        [Fact]
        public async Task JwksIsFetchedWithTheClientIdUrlEncodedSoThatEncodedClientIdsCannotResolveToADifferentClient() {
            var (outcome, fetchedUris) = await VerifyOutcome("/v1/clients/%63lient_abc", "%63lient_abc");
            outcome.Should().Be("accepted");
            fetchedUris.Should().ContainSingle().Which.AbsolutePath.Should().Be("/v1/clients/%2563lient_abc/.well-known/openid-configuration/jwks");
        }
    }
}
