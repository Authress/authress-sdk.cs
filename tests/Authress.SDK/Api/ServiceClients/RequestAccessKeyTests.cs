using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Authress.SDK.Client;
using Authress.SDK.DTO;
using FluentAssertions;
using Moq;
using Moq.Protected;
using Xunit;

namespace Authress.SDK.UnitTests
{
    public class RequestAccessKeyTests
    {
        private const string ResponseJson = "{\"clientId\":\"sc_fixture\",\"keyId\":\"abcd\",\"algorithm\":\"EdDSA\",\"accessKey\":\"x\"}";

        private class CapturedRequest
        {
            public HttpMethod Method { get; set; }
            public string Path { get; set; }
            public string Body { get; set; }
        }

        private static async Task<(ClientAccessKey Result, CapturedRequest Request)> Request(ClientAccessKey accessKey, bool passAccessKey)
        {
            var captured = new CapturedRequest();
            var mockHttpClient = new Mock<HttpClientHandler>(MockBehavior.Strict);
            mockHttpClient.Protected().Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns(async (HttpRequestMessage request, CancellationToken token) =>
            {
                captured.Method = request.Method;
                captured.Path = request.RequestUri.AbsolutePath;
                captured.Body = await request.Content.ReadAsStringAsync();
                return new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent(ResponseJson, Encoding.UTF8, "application/json") };
            });

            var mockFactory = new Mock<IHttpClientHandlerFactory>(MockBehavior.Strict);
            mockFactory.Setup(factory => factory.Create()).Returns(mockHttpClient.Object);
            var client = new AuthressClient(null, new AuthressSettings { AdditionalRetries = 0 }, mockFactory.Object);

            var result = passAccessKey ? await client.RequestAccessKey("sc_fixture", accessKey) : await client.RequestAccessKey("sc_fixture");
            return (result, captured);
        }

        [Fact]
        public async Task UploadedPublicKeyAndAlgorithmArePostedAsTheOnlyBodyFields()
        {
            var (_, request) = await Request(new ClientAccessKey { PublicKey = "MCowBQYDK2VwAyEA", Algorithm = "RS512" }, true);

            request.Method.Should().Be(HttpMethod.Post);
            request.Path.Should().Be("/v1/clients/sc_fixture/access-keys");
            request.Body.Should().Be("{\"publicKey\":\"MCowBQYDK2VwAyEA\",\"algorithm\":\"RS512\"}");
        }

        [Fact]
        public async Task OmittedAccessKeyPostsTheSameEmptyObjectAsBefore()
        {
            var (_, request) = await Request(null, false);

            request.Method.Should().Be(HttpMethod.Post);
            request.Path.Should().Be("/v1/clients/sc_fixture/access-keys");
            request.Body.Should().Be("{}");
        }

        [Fact]
        public async Task ResponseAlgorithmIsReturned()
        {
            var (result, _) = await Request(null, false);

            result.Algorithm.Should().Be("EdDSA");
            result.KeyId.Should().Be("abcd");
        }
    }
}
