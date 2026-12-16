using System;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Newtonsoft.Json;

namespace Authress.SDK.DTO
{

    /// <summary>
    /// A client configuration.
    /// </summary>
    [DataContract]
    public class ClientAccessKey
    {
        /// <summary>
        /// The unique id of the client.
        /// </summary>
        /// <value>The unique id of the client.</value>
        [DataMember(Name = "keyId", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "keyId")]
        public string KeyId { get; set; }

        /// <summary>
        /// The unique id of the client.
        /// </summary>
        /// <value>The unique id of the client.</value>
        [DataMember(Name = "clientId", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "clientId")]
        public string ClientId { get; set; }

        /// <summary>
        /// Gets or Sets GenerationDate
        /// </summary>
        [DataMember(Name = "generationDate", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "generationDate")]
        public DateTimeOffset? GenerationDate { get; set; }

        /// <summary>
        /// An encoded access key which contains identifying information for client access token creation. For direct use with the Authress SDKs, not meant to be decoded. Must be saved on creted, as it will never be returned from the API ever again. Authress only saved the corresponding public key to verify private access keys.
        /// </summary>
        /// <value>An encoded access key which contains identifying information for client access token creation. For direct use with the Authress SDKs, not meant to be decoded. Must be saved on creted, as it will never be returned from the API ever again. Authress only saved the corresponding public key to verify private access keys.</value>
        [DataMember(Name = "accessKey", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "accessKey")]
        public string AccessKey { get; set; }

        /// <summary>
        /// The client secret returned by the API when the key is created. Never sent in requests.
        /// </summary>
        /// <value>The client secret.</value>
        [DataMember(Name = "clientSecret", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "clientSecret", NullValueHandling = NullValueHandling.Ignore)]
        public string ClientSecret { get; set; }

        /// <summary>
        /// Specify a public key on access key creation to bring your own private key. When left blank, Authress will automatically generate a private and public key pair and then return the private key as part of the request. This property holds the DER-encoded SPKI public key as a base64 string.
        /// </summary>
        /// <value>The DER-encoded SPKI public key as a base64 string.</value>
        [DataMember(Name = "publicKey", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "publicKey", NullValueHandling = NullValueHandling.Ignore)]
        public string PublicKey { get; set; }

        /// <summary>
        /// The signing algorithm of the key. When specifying a `publicKey` this is optional, when it is not specified it is determined from the key: Ed25519 keys are EdDSA and RSA keys are RS512. Keys that Authress generates are always EdDSA.
        /// </summary>
        /// <value>The signing algorithm of the key.</value>
        [DataMember(Name = "algorithm", EmitDefaultValue = false)]
        [JsonProperty(PropertyName = "algorithm", NullValueHandling = NullValueHandling.Ignore)]
        public string Algorithm { get; set; }
    }

    /// <summary>
    /// Access key request for POST. The API rejects any property other than publicKey and algorithm.
    /// </summary>
    public class AccessKeyRequest
    {
        /// <summary>The DER-encoded SPKI public key as a base64 string.</summary>
        [JsonProperty(PropertyName = "publicKey", NullValueHandling = NullValueHandling.Ignore)]
        public string PublicKey { get; set; }

        /// <summary>The signing algorithm of the key.</summary>
        [JsonProperty(PropertyName = "algorithm", NullValueHandling = NullValueHandling.Ignore)]
        public string Algorithm { get; set; }
    }
}
