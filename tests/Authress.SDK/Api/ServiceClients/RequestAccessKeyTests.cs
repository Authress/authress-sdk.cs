using System;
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
using Newtonsoft.Json.Linq;
using Xunit;

namespace Authress.SDK.UnitTests
{
    public class RequestAccessKeyTests
    {
        private const string PublicKey = "MCowBQYDK2VwAyEA";

        private class CapturedRequest
        {
            public HttpMethod Method { get; set; }
            public string Path { get; set; }
            public string ContentType { get; set; }
            public string Body { get; set; }
        }

        private static async Task<(ClientAccessKey Result, CapturedRequest Request)> Request(ClientAccessKey accessKey, bool passAccessKey, string responseJson = "{\"keyId\":\"abcd\"}")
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
                captured.ContentType = request.Content.Headers.ContentType.MediaType;
                captured.Body = await request.Content.ReadAsStringAsync();
                return new HttpResponseMessage { StatusCode = HttpStatusCode.Created, Content = new StringContent(responseJson, Encoding.UTF8, "application/links+json") };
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
            var (_, request) = await Request(new ClientAccessKey { PublicKey = PublicKey, Algorithm = "RS512" }, true);

            request.Method.Should().Be(HttpMethod.Post);
            request.Path.Should().Be("/v1/clients/sc_fixture/access-keys");
            request.ContentType.Should().Be("application/json");
            JToken.DeepEquals(JToken.Parse(request.Body), JToken.Parse("{\"publicKey\":\"MCowBQYDK2VwAyEA\",\"algorithm\":\"RS512\"}")).Should().BeTrue(request.Body);
        }

        [Fact]
        public async Task ReadOnlyPropertiesAreNeverPosted()
        {
            var accessKey = new ClientAccessKey
            {
                KeyId = "abcd",
                ClientId = "sc_fixture",
                GenerationDate = DateTimeOffset.Parse("2024-01-15T12:00:00Z"),
                ClientSecret = "secret",
                AccessKey = "x",
                PublicKey = PublicKey
            };

            var (_, request) = await Request(accessKey, true);

            request.Body.Should().Be("{\"publicKey\":\"MCowBQYDK2VwAyEA\"}");
        }

        [Fact]
        public async Task OmittedAccessKeyPostsAnEmptyObject()
        {
            var (_, request) = await Request(null, false);

            request.Path.Should().Be("/v1/clients/sc_fixture/access-keys");
            request.ContentType.Should().Be("application/json");
            request.Body.Should().Be("{}");
        }

        [Fact]
        public async Task AllSevenResponsePropertiesAreReadFromLinksJson()
        {
            var responseJson = "{\"keyId\":\"abcd\",\"clientId\":\"sc_fixture\",\"publicKey\":\"MCowBQYDK2VwAyEA\",\"algorithm\":\"EdDSA\",\"generationDate\":\"2024-01-15T12:00:00.000Z\",\"clientSecret\":\"secret\",\"accessKey\":\"sc_fixture.abcd.acc_fixture.key\"}";

            var (result, _) = await Request(null, false, responseJson);

            result.KeyId.Should().Be("abcd");
            result.ClientId.Should().Be("sc_fixture");
            result.PublicKey.Should().Be(PublicKey);
            result.Algorithm.Should().Be("EdDSA");
            result.GenerationDate.Should().Be(DateTimeOffset.Parse("2024-01-15T12:00:00Z"));
            result.ClientSecret.Should().Be("secret");
            result.AccessKey.Should().Be("sc_fixture.abcd.acc_fixture.key");
        }

        [Fact]
        public async Task ResponseWithOnlyKeyIdLeavesEveryOtherPropertyNull()
        {
            var (result, _) = await Request(null, false, "{\"keyId\":\"abcd\"}");

            result.KeyId.Should().Be("abcd");
            result.ClientId.Should().BeNull();
            result.PublicKey.Should().BeNull();
            result.Algorithm.Should().BeNull();
            result.GenerationDate.Should().BeNull();
            result.ClientSecret.Should().BeNull();
            result.AccessKey.Should().BeNull();
        }
    }
}
