namespace DART.Multiplayer.Contracts
{
    public sealed class StreamingAuthorization
    {
        public string RoomId { get; set; } = "";

        public string BoardId { get; set; } = "";

        public string RoomProof { get; set; } = "";

        public int ExpiresIn { get; set; }
    }
}