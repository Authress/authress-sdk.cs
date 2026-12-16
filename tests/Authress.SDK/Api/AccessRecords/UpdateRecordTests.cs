using System;
using System.Collections.Generic;
using System.Linq;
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
    public class UpdateRecordTests
    {
        private class CapturedRequest
        {
            public HttpMethod Method { get; set; }
            public string Path { get; set; }
            public IEnumerable<string> IfUnmodifiedSince { get; set; }
            public int RequestCount { get; set; }
        }

        private static async Task<CapturedRequest> Update(DateTimeOffset? expectedLastModifiedTime)
        {
            var captured = new CapturedRequest();
            var mockHttpClient = new Mock<HttpClientHandler>(MockBehavior.Strict);
            mockHttpClient.Protected().Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns((HttpRequestMessage request, CancellationToken token) =>
            {
                captured.RequestCount++;
                captured.Method = request.Method;
                captured.Path = request.RequestUri.AbsolutePath;
                captured.IfUnmodifiedSince = request.Headers.TryGetValues("If-Unmodified-Since", out var values) ? values.ToList() : null;
                return Task.FromResult(new HttpResponseMessage { StatusCode = HttpStatusCode.OK, Content = new StringContent("{\"recordId\":\"rec_fixture\"}", Encoding.UTF8, "application/links+json") });
            });

            var mockFactory = new Mock<IHttpClientHandlerFactory>(MockBehavior.Strict);
            mockFactory.Setup(factory => factory.Create()).Returns(mockHttpClient.Object);
            var client = new AuthressClient(null, new AuthressSettings { AdditionalRetries = 0 }, mockFactory.Object);

            await client.UpdateRecord("rec_fixture", new AccessRecord { Name = "Fixture" }, expectedLastModifiedTime);
            return captured;
        }

        [Fact]
        public async Task UpdateIsSentAsAPutToTheRecordUrl()
        {
            var request = await Update(null);

            request.RequestCount.Should().Be(1);
            request.Method.Should().Be(HttpMethod.Put);
            request.Path.Should().Be("/v1/records/rec_fixture");
        }

        [Fact]
        public async Task ExpectedLastModifiedTimeIsSentAsIfUnmodifiedSince()
        {
            var request = await Update(DateTimeOffset.Parse("2024-01-15T13:00:00+01:00"));

            request.IfUnmodifiedSince.Should().Equal("2024-01-15T12:00:00.000Z");
        }

        [Fact]
        public async Task NoIfUnmodifiedSinceIsSentWithoutAnExpectedLastModifiedTime()
        {
            var request = await Update(null);

            request.IfUnmodifiedSince.Should().BeNull();
        }
    }
}
