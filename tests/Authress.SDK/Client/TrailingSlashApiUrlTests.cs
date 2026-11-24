using System.Threading.Tasks;
using Authress.SDK.Client;
using Authress.SDK.Utilities;
using FluentAssertions;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Authress.SDK.UnitTests.Client
{
    public class TrailingSlashApiUrlTests
    {
        private const string eddsaAccessKey = "CLIENT.KEY.ACCOUNT.MC4CAQAwBQYDK2VwBCIEIIM7npIckfT431rYzEeF+hCqvHogpOllmVSgINwqQv+g";

        [Theory]
        [InlineData("https://authress.company.com/", "https://authress.company.com")]
        [InlineData("https://authress.company.com//", "https://authress.company.com")]
        [InlineData("authress.company.com//", "https://authress.company.com")]
        [InlineData("localhost:3000/", "http://localhost:3000")]
        [InlineData("https://authress.company.com/prefix/", "https://authress.company.com/prefix")]
        public void SanitizeUrlRemovesTrailingSlashes(string rawUrl, string expected) {
            Sanitizers.SanitizeUrl(rawUrl).Should().Be(expected);
        }

        [Theory]
        [InlineData("https://authress.company.com//", "https://authress.company.com")]
        [InlineData("https://account.api.authress.io/", "https://account.login.authress.io")]
        public void SanitizeIssuerUrlRemovesTrailingSlashes(string rawUrl, string expected) {
            Sanitizers.SanitizeIssuerUrl(rawUrl).Should().Be(expected);
        }

        [Fact]
        public void SettingsApiUrlHasNoTrailingSlash() {
            new AuthressSettings { AuthressApiUrl = "https://authress.company.com//" }.AuthressApiUrl.Should().Be("https://authress.company.com");
        }

        [Theory]
        [InlineData("https://authress.company.com/")]
        [InlineData("https://authress.company.com//")]
        public async Task ServiceClientTokenIssuerHasNoEmptyPathSegments(string customDomain) {
            var token = await new AuthressClientTokenProvider(eddsaAccessKey, customDomain).GetBearerToken();

            var issuer = JObject.Parse(Base64UrlEncoder.Decode(token.Split('.')[1]))["iss"].ToString();
            issuer.Should().Be("https://authress.company.com/v1/clients/CLIENT");
        }
    }
}
