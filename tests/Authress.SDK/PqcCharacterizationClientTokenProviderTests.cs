using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NSec.Cryptography;
using Xunit;

namespace Authress.SDK.UnitTests
{
    /// <summary>
    /// Pins the CURRENT service client token signing behavior using the shared PQC fixture access key.
    /// </summary>
    public class PqcCharacterizationClientTokenProviderTests
    {
        private static readonly JObject Fixture = (JObject)JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pqc-fixtures.json")))["serviceClientAccessKey"];
        private static string AccessKey => (string)Fixture["accessKey"];
        private const string CustomDomain = "auth.example.com";

        private static byte[] FromBase64Url(string value) {
            var padded = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(padded + new string('=', (4 - padded.Length % 4) % 4));
        }

        private static JObject DecodePart(string token, int index) => JObject.Parse(Encoding.UTF8.GetString(FromBase64Url(token.Split('.')[index])));

        [Fact]
        public async Task GetBearerToken_ProducesAnEdDsaTokenWithTheAccessKeyKeyId() {
            var token = await new AuthressClientTokenProvider(AccessKey, CustomDomain).GetBearerToken();

            token.Split('.').Should().HaveCount(3);
            var header = DecodePart(token, 0);
            ((string)header["alg"]).Should().Be("EdDSA");
            ((string)header["kid"]).Should().Be((string)Fixture["keyId"]);
            ((string)header["typ"]).Should().Be("at+jwt");
        }

        [Fact]
        public async Task GetBearerToken_PayloadCarriesIssuerSubClientIdAndAudienceFromTheAccessKey() {
            var token = await new AuthressClientTokenProvider(AccessKey, CustomDomain).GetBearerToken();

            var payload = DecodePart(token, 1);
            ((string)payload["iss"]).Should().Be("https://auth.example.com/v1/clients/sc_fixture");
            ((string)payload["sub"]).Should().Be((string)Fixture["clientId"]);
            ((string)payload["client_id"]).Should().Be((string)Fixture["clientId"]);
            ((string)payload["aud"]).Should().Be((string)Fixture["audience"]);
            ((string)payload["scopes"]).Should().Be("openid");
        }

        [Fact]
        public async Task GetBearerToken_PayloadLifetimeIsOneDayWithNotBeforeTenMinutesBeforeIssuedAt() {
            var token = await new AuthressClientTokenProvider(AccessKey, CustomDomain).GetBearerToken();

            var payload = DecodePart(token, 1);
            var issuedAt = (long)payload["iat"];
            ((long)payload["exp"]).Should().Be(issuedAt + 86400);
            ((long)payload["nbf"]).Should().Be(issuedAt - 600);
        }

        [Fact]
        public async Task GetBearerToken_SignatureVerifiesAgainstTheFixturePublicJwk() {
            var token = await new AuthressClientTokenProvider(AccessKey, CustomDomain).GetBearerToken();
            token.Split('.').Should().HaveCount(3);

            var parts = token.Split('.');
            var publicKey = PublicKey.Import(SignatureAlgorithm.Ed25519, FromBase64Url((string)Fixture["publicJwk"]["x"]), KeyBlobFormat.RawPublicKey);
            var isValid = SignatureAlgorithm.Ed25519.Verify(publicKey, Encoding.UTF8.GetBytes($"{parts[0]}.{parts[1]}"), FromBase64Url(parts[2]));

            isValid.Should().BeTrue();
        }

        [Fact]
        public async Task GetBearerToken_SignatureDoesNotVerifyWhenThePayloadIsChanged() {
            var token = await new AuthressClientTokenProvider(AccessKey, CustomDomain).GetBearerToken();
            token.Split('.').Should().HaveCount(3);

            var parts = token.Split('.');
            var tamperedPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(DecodePart(token, 1).ToString(Newtonsoft.Json.Formatting.None).Replace("sc_fixture", "sc_other"))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var publicKey = PublicKey.Import(SignatureAlgorithm.Ed25519, FromBase64Url((string)Fixture["publicJwk"]["x"]), KeyBlobFormat.RawPublicKey);

            SignatureAlgorithm.Ed25519.Verify(publicKey, Encoding.UTF8.GetBytes($"{parts[0]}.{tamperedPayload}"), FromBase64Url(parts[2])).Should().BeFalse();
        }

        [Fact]
        public async Task GetBearerToken_ReturnsTheSameCachedTokenOnTheSecondCall() {
            var provider = new AuthressClientTokenProvider(AccessKey, CustomDomain);

            var first = await provider.GetBearerToken();
            var second = await provider.GetBearerToken();

            first.Should().NotBeNullOrEmpty();
            second.Should().Be(first);
        }

        [Fact]
        public async Task GetBearerToken_ReturnsTheCachedTokenEvenWhenTheFallbackDomainChanges() {
            var provider = new AuthressClientTokenProvider(AccessKey);

            var first = await provider.GetBearerToken("fallback-one.example.com");
            var second = await provider.GetBearerToken("fallback-two.example.com");

            ((string)DecodePart(first, 1)["iss"]).Should().Be("https://fallback-one.example.com/v1/clients/sc_fixture");
            second.Should().Be(first);
        }

        [Fact]
        public async Task GetBearerToken_WithoutACustomDomainOrFallbackUsesTheAccountApiDomainAsIssuer() {
            var token = await new AuthressClientTokenProvider(AccessKey).GetBearerToken();

            ((string)DecodePart(token, 1)["iss"]).Should().Be("https://acc_fixture.api.authress.io/v1/clients/sc_fixture");
        }

        [Fact]
        public void Constructor_WithAnAccessKeyThatIsNotInAnyKnownFormat_ThrowsIndexOutOfRangeException() {
            Action construct = () => new AuthressClientTokenProvider("not-an-access-key", CustomDomain);

            construct.Should().Throw<IndexOutOfRangeException>();
        }

        [Fact]
        public async Task GetBearerToken_WithAPrivateKeyThatIsNotBase64_ThrowsFormatException() {
            var provider = new AuthressClientTokenProvider("sc_fixture.sc-ed-1.acc_fixture.!!not-base64!!", CustomDomain);

            Func<Task> getToken = () => provider.GetBearerToken();

            await getToken.Should().ThrowAsync<FormatException>();
        }

        [Fact]
        public async Task GetBearerToken_WithBase64ThatIsNotAPkcs8Ed25519PrivateKey_ThrowsFormatException() {
            var provider = new AuthressClientTokenProvider("sc_fixture.sc-ed-1.acc_fixture.AAAAAAAAAAAAAAAA", CustomDomain);

            Func<Task> getToken = () => provider.GetBearerToken();

            await getToken.Should().ThrowAsync<FormatException>();
        }
    }
}
