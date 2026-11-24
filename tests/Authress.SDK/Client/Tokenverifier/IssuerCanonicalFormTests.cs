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

        private static readonly Key signingKey = Key.Create(SignatureAlgorithm.Ed25519);

        private static string Base64Url(byte[] bytes) {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static string SignToken(string issuer, string subject, string keyId) {
            var header = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { alg = "EdDSA", kid = keyId })));
            var payload = Base64Url(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new {
                iss = issuer, sub = subject, exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
            })));
            var signature = SignatureAlgorithm.Ed25519.Sign(signingKey, Encoding.UTF8.GetBytes($"{header}.{payload}"));
            return $"{header}.{payload}.{Base64Url(signature)}";
        }

        private static async Task<(string, List<Uri>)> VerifyOutcome(string issuerPath, string subject, string userinfo = "") {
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
                await tokenVerifier.VerifyToken(SignToken($"{CustomDomain.Replace("://", $"://{userinfo}")}{issuerPath}", subject, keyId));
                return ("accepted", fetchedUris);
            } catch (Exception) {
                return ("rejected", fetchedUris);
            }
        }

        public static IEnumerable<object[]> Cases() {
            yield return new object[] { "service client token with its own sub", $"/v1/clients/{ClientId}", ClientId, "accepted" };
            yield return new object[] { "service client token claiming another sub", $"/v1/clients/{ClientId}", "user_alice", "rejected" };
            yield return new object[] { "issuer with no path", "", "user_alice", "accepted" };
            yield return new object[] { "issuer with an arbitrary non-client path", "/tenant/custom", "user_alice", "accepted" };
            yield return new object[] { "service client with trailing slash and its own sub", $"/v1/clients/{ClientId}/", ClientId, "accepted" };
            yield return new object[] { "service client with trailing slash claiming another sub", $"/v1/clients/{ClientId}/", "user_alice", "rejected" };
            yield return new object[] { "trailing dot segment hides the client id", $"/v1/clients/{ClientId}/.", "user_alice", "rejected" };
            yield return new object[] { "dot segment inside the path", $"/v1/./clients/{ClientId}", ClientId, "rejected" };
            yield return new object[] { "parent segment redirects the client id after the sub match", $"/v1/clients/user_alice/../{ClientId}", "user_alice", "rejected" };
            yield return new object[] { "parent segment moves the path out of the clients prefix", $"/v1/x/../clients/{ClientId}", "user_alice", "rejected" };
            yield return new object[] { "percent-encoded dot segment", $"/v1/clients/{ClientId}/%2e", "user_alice", "rejected" };
            yield return new object[] { "backslash treated as a path separator", $"/v1/clients/{ClientId}\\.", "user_alice", "rejected" };
            yield return new object[] { "query appended to the issuer swallows the jwks path", "/v1/clients/user_alice?", "user_alice", "rejected" };
            yield return new object[] { "fragment appended to the issuer swallows the jwks path", $"/v1/clients/{ClientId}#", ClientId, "rejected" };
            yield return new object[] { "issuer with a deep non-client path", "/a/b/c/d", "user_alice", "accepted" };
            yield return new object[] { "issuer with a version-like dotted segment", "/v1.0/tenants/acme", "user_alice", "accepted" };
            yield return new object[] { "issuer with deep path and trailing slash", "/a/b/c/", "user_alice", "accepted" };
            yield return new object[] { "client path nested below another prefix is not a service client issuer", $"/tenant/v1/clients/{ClientId}", "user_alice", "accepted" };
            yield return new object[] { "client path with extra segment is not a service client issuer", $"/v1/clients/{ClientId}/extra", "user_alice", "accepted" };
            yield return new object[] { "empty segment in a non-client path", "/tenant//custom", "user_alice", "rejected" };
            yield return new object[] { "double trailing slash", $"/v1/clients/{ClientId}//", "user_alice", "rejected" };
            yield return new object[] { "trailing newline", $"/v1/clients/{ClientId}\n", "user_alice", "rejected" };
            yield return new object[] { "percent-encoded slash in a segment", "/tenant/a%2Fb", "user_alice", "rejected" };
            yield return new object[] { "percent-encoded backslash in a segment", "/tenant/a%5cb", "user_alice", "rejected" };
            yield return new object[] { "parent segment in a non-client path", "/a/b/../c", "user_alice", "rejected" };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public async Task IssuerCanonicalForm(string label, string issuerPath, string subject, string expected) {
            label.Should().NotBeEmpty();
            var (outcome, fetchedUris) = await VerifyOutcome(issuerPath, subject);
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
        public async Task JwksIsFetchedFromTheClientPathForATrailingSlashIssuerWithItsOwnSub() {
            var (outcome, fetchedUris) = await VerifyOutcome($"/v1/clients/{ClientId}/", ClientId);
            outcome.Should().Be("accepted");
            fetchedUris.Should().ContainSingle().Which.AbsolutePath.Should().Be($"/v1/clients/{ClientId}/.well-known/openid-configuration/jwks");
        }
    }
}
