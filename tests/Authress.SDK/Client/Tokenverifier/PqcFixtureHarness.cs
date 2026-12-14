using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Authress.SDK.Client;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Moq.Protected;
using Newtonsoft.Json.Linq;

namespace Authress.SDK.UnitTests.TokenVerifier
{
    internal class VerificationOutcome
    {
        public VerifiedUserIdentity Identity { get; set; }
        public Exception Error { get; set; }
        public List<string> RequestedUrls { get; set; }
    }

    internal static class PqcFixtureHarness
    {
        public static readonly JObject Fixtures = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pqc-fixtures.json")));

        public static string CustomDomain => (string)Fixtures["customDomain"];

        public static IEnumerable<object[]> AccountTokenNames() => ((JObject)Fixtures["tokens"]).Properties().Select(p => new object[] { p.Name });
        public static IEnumerable<object[]> ServiceClientTokenNames() => ((JObject)Fixtures["serviceClientTokens"]).Properties().Select(p => new object[] { p.Name });

        public static string TokenOf(string group, string name) => (string)Fixtures[group][name]["token"];
        public static string SubOf(string token) => (string)JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(PadBase64Url(token.Split('.')[1]))))["sub"];

        public static string PadBase64Url(string value) {
            var padded = value.Replace('-', '+').Replace('_', '/');
            return padded + new string('=', (4 - padded.Length % 4) % 4);
        }

        // The JWKS cache is static and keyed by issuer and kid, and every fixture token shares the same issuers and kids across different JWKS variants.
        private static void EvictJwksCache() {
            var cache = (IMemoryCache)typeof(SDK.TokenVerifier).GetField("jwkCache", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var issuers = new[] { (string)Fixtures["issuer"], (string)Fixtures["serviceClientIssuer"] };
            var kids = ((JObject)Fixtures["tokens"]).Properties().Concat(((JObject)Fixtures["serviceClientTokens"]).Properties()).Select(p => (string)p.Value["kid"]).Distinct();
            foreach (var issuer in issuers) {
                foreach (var kid in kids) {
                    cache.Remove($"{issuer}|{kid}");
                }
            }
        }

        public static Task<VerificationOutcome> Verify(string group, string tokenName) {
            var fixture = Fixtures[group][tokenName];
            return VerifyToken((string)fixture["token"], (string)fixture["jwks"]);
        }

        public static Task<VerificationOutcome> VerifyToken(string token, string jwksVariantName) {
            return VerifyTokenWithJwksJson(token, Fixtures["jwks"][jwksVariantName].ToString(Newtonsoft.Json.Formatting.None), CustomDomain);
        }

        public static string JwksJsonWithoutKeysOfUnknownAlg(string jwksVariantName) {
            var known = new[] { "EdDSA", "RS256", "RS512" };
            var keys = ((JArray)Fixtures["jwks"][jwksVariantName]["keys"]).Where(key => key["alg"] == null || known.Contains((string)key["alg"]));
            return new JObject { ["keys"] = new JArray(keys) }.ToString(Newtonsoft.Json.Formatting.None);
        }

        public static Task<VerificationOutcome> VerifyTokenWithoutKeysOfUnknownAlg(string group, string tokenName) {
            var fixture = Fixtures[group][tokenName];
            return VerifyTokenWithJwksJson((string)fixture["token"], JwksJsonWithoutKeysOfUnknownAlg((string)fixture["jwks"]), CustomDomain);
        }

        public static async Task<VerificationOutcome> VerifyTokenWithJwksJson(string token, string jwksJson, string customDomain) {
            EvictJwksCache();
            var requestedUrls = new List<string>();
            var jwksUrls = ((JObject)Fixtures["jwksUrls"]).Properties().Select(p => (string)p.Value).ToHashSet();

            var mockHttpClient = new Mock<HttpClientHandler>(MockBehavior.Strict);
            mockHttpClient.Protected().Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .Returns((HttpRequestMessage request, CancellationToken _) => {
                    var url = request.RequestUri.ToString();
                    requestedUrls.Add(url);
                    if (!jwksUrls.Contains(url)) {
                        return Task.FromResult(new HttpResponseMessage { StatusCode = HttpStatusCode.NotFound, Content = new StringContent("{}") });
                    }
                    return Task.FromResult(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent(jwksJson, System.Text.Encoding.UTF8, "application/json") });
                });
            var mockFactory = new Mock<IHttpClientHandlerFactory>(MockBehavior.Strict);
            mockFactory.Setup(factory => factory.Create()).Returns(mockHttpClient.Object);

            var tokenVerifier = new SDK.TokenVerifier(customDomain, new HttpClientProvider(new AuthressSettings { AuthressApiUrl = (string)Fixtures["issuer"] }, null, mockFactory.Object));
            try {
                var identity = await tokenVerifier.VerifyToken(token);
                return new VerificationOutcome { Identity = identity, RequestedUrls = requestedUrls };
            } catch (Exception error) {
                return new VerificationOutcome { Error = error, RequestedUrls = requestedUrls };
            }
        }
    }
}
