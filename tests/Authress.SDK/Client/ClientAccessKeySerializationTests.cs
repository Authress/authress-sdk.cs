using System.Threading.Tasks;
using Authress.SDK.Client;
using Authress.SDK.DTO;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Authress.SDK.UnitTests
{
    public class ClientAccessKeySerializationTests
    {
        private static async Task<JObject> SerializeAsRequestBody(ClientAccessKey key) {
            var body = await key.ToHttpContent().ReadAsStringAsync();
            return JObject.Parse(body);
        }

        [Fact]
        public async Task Deserialize_WithAlgorithmAndPublicKey_PopulatesBoth() {
            var json = "{\"keyId\":\"key_1\",\"algorithm\":\"RS512\",\"publicKey\":\"MIIBIjANBgkq\"}";
            var content = new System.Net.Http.StringContent(json);

            var key = await content.ReadAsAsync<ClientAccessKey>();

            key.Algorithm.Should().Be("RS512");
            key.PublicKey.Should().Be("MIIBIjANBgkq");
        }

        [Fact]
        public async Task Serialize_WithAlgorithmAndPublicKey_IncludesBoth() {
            var body = await SerializeAsRequestBody(new ClientAccessKey { Algorithm = "EdDSA", PublicKey = "MCowBQYDK2VwAyEA" });

            ((string)body["algorithm"]).Should().Be("EdDSA");
            ((string)body["publicKey"]).Should().Be("MCowBQYDK2VwAyEA");
        }

        [Fact]
        public async Task Serialize_WithoutAlgorithmAndPublicKey_OmitsBothKeys() {
            var body = await SerializeAsRequestBody(new ClientAccessKey { KeyId = "key_1" });

            body.ContainsKey("algorithm").Should().BeFalse();
            body.ContainsKey("publicKey").Should().BeFalse();
        }

        [Fact]
        public async Task Deserialize_WithUnknownAlgorithm_DoesNotThrow() {
            var content = new System.Net.Http.StringContent("{\"keyId\":\"key_1\",\"algorithm\":\"ML-DSA-44\"}");

            var key = await content.ReadAsAsync<ClientAccessKey>();

            key.Algorithm.Should().Be("ML-DSA-44");
        }
    }
}
