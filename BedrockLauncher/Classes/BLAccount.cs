using Newtonsoft.Json;

namespace BedrockLauncher.Classes
{
    public class BLAccount
    {
        public string Id { get; set; }
        public string Xuid { get; set; }
        public string Gamertag { get; set; }
        [JsonIgnore]
        public string UserName { get; set; }

        public BLAccount() { }
        public BLAccount(string id, string xuid, string gamertag)
        {
            Id = id;
            Xuid = xuid;
            Gamertag = gamertag;
        }
    }

}
