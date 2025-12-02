using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace EbstoreAgent
{

    [Serializable]
    public class DerivativeMessage : MessageBase
    {
        [JsonProperty("derivativeFilename")]
        public string DerivativeFilename { get; set; }

        [JsonProperty("derivativeFileType")]
        public string DerivativeFileType { get; set; }

        [JsonProperty("objectFileType")]
        public string ObjectFileType { get; set; }

        [JsonProperty("script")]
        public string Script { get; set; }
    }

    [Serializable]
    class ReservationMessage : MessageBase
    {
        [JsonProperty("reservation")]
        public string Reservation { get; set; }
    }

    [Serializable]
    public class MessageBase
    {
        [JsonProperty("command")]
        public string Command { get; set; }

        [JsonProperty("machineId")]
        public string MachineId { get; set; }

        [JsonProperty("hash")]
        public string Hash { get; set; }

        [JsonProperty("stripe")]
        public int Stripe { get; set; }

        [JsonProperty("stripeCount")]
        public int StripeCount { get; set; }

        [JsonProperty("extension")]
        public string Extension { get; set; }

        [JsonProperty("filename")]
        public string Filename { get; set; }

        [JsonProperty("objectId")]
        public string ObjectId { get; set; }
    }
}
