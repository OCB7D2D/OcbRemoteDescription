public class NetPkgCustomInfo : NetPackage
{

    private const ulong RequestCooldown = 15;
    private const float RequestRangeTolerance = 2f;
    private static readonly System.Collections.Generic.Dictionary<int, ulong> LastRequests
        = new System.Collections.Generic.Dictionary<int, ulong>();
    private static ulong NextRequestId = 0;

    public static Vector3i LastPosition = Vector3i.zero;
    public static Vector3i LastRequestPosition = Vector3i.zero;
    public static int LastType = BlockValue.Air.type;
    public static string LastText = string.Empty;
    public static ulong LastTick = 0;
    public static ulong LastAsk = 0;
    public static ulong LastRequestId = 0;

    private static void PruneExpiredRequests(ulong now)
    {
        if (LastRequests.Count < 256) return;
        var expired = new System.Collections.Generic.List<int>();
        foreach (var request in LastRequests)
        {
            if (now >= request.Value
                && now - request.Value >= RequestCooldown)
                expired.Add(request.Key);
        }
        foreach (int senderId in expired)
            LastRequests.Remove(senderId);
    }

    public static void ResetInfo(ref ModEvents.SGameStartDoneData _data)
    {
        LastPosition = Vector3i.zero;
        LastType = BlockValue.Air.type;
        LastText = string.Empty;
        LastTick = 0;
        LastAsk = 0;
        LastRequestId = 0;
        LastRequestPosition = Vector3i.zero;
        NextRequestId = 0;
        LastRequests.Clear();
    }

    private Vector3i Position = Vector3i.zero;
    private int BlockType = BlockValue.Air.type;
    private string Text = string.Empty;
    private ulong RequestId = 0;

    // Request server to answer with custom description
    // We currently abuse the same package for both ways
    // Could reduce the overhead a little by using either
    // A dedicated class or some dynamic switch flag 
    public NetPkgCustomInfo ToServer(Vector3i position)
    {
        Position = position == null ? Vector3i.zero : position;
        Text = string.Empty;
        BlockType = 0;
        if (++NextRequestId == 0) NextRequestId = 1;
        RequestId = NextRequestId;
        LastRequestId = RequestId;
        LastRequestPosition = Position;
        return this;
    }

    // Provide custom description to the client
    public NetPkgCustomInfo ToClient(Vector3i position, int type, string text, ulong requestId)
    {
        Position = position == null ? Vector3i.zero : position;
        Text = text == null ? string.Empty : text;
        BlockType = type;
        RequestId = requestId;
        return this;
    }

    public override void read(PooledBinaryReader _br)
    {
        Position = new Vector3i(
            _br.ReadInt32(),
            _br.ReadInt32(),
            _br.ReadInt32());
        Text = _br.ReadString();
        BlockType = _br.ReadInt32();
        RequestId = _br.ReadUInt64();
    }

    public override void write(PooledBinaryWriter _bw)
    {
        base.write(_bw);
        _bw.Write(Position.x);
        _bw.Write(Position.y);
        _bw.Write(Position.z);
        _bw.Write(Text);
        _bw.Write(BlockType);
        _bw.Write(RequestId);
    }

    public override void ProcessPackage(World _world, GameManager _callbacks)
    {
        if (_world == null) return;
        if (!ConnectionManager.Instance.IsServer)
        {
            if (RequestId == 0 || RequestId != LastRequestId
                || Position != LastRequestPosition)
                return;
            LastTick = GameTimer.Instance.ticks;
            LastPosition = Position;
            LastText = Text;
            LastType = BlockType;
        }
        else
        {
            if (Sender == null) return;
            int senderId = Sender.entityId;
            ulong now = GameTimer.Instance.ticks;
            PruneExpiredRequests(now);
            if (LastRequests.TryGetValue(senderId, out ulong lastRequest)
                && now >= lastRequest
                && now - lastRequest < RequestCooldown)
                return;
            LastRequests[senderId] = now;

            EntityPlayer player = _world.GetEntity(senderId) as EntityPlayer;
            if (player == null) return;

            BlockValue block = _world.GetBlock(Position);
            if (block.type == BlockValue.Air.type || block.Block == null
                || !block.Block.Properties.GetBool("RemoteDescription"))
                return;

            float maxDistance = (float)System.Math.Sqrt(
                block.Block.GetActivationDistanceSq()) + RequestRangeTolerance;
            if (player.GetDistanceSq(Position.ToVector3()) > maxDistance * maxDistance)
                return;

            // Invoke the original implementation to get the string
            string info = block.Block.GetCustomDescription(Position, block);
            // Send information to connected client
            Sender.SendPackage(NetPackageManager
                .GetPackage<NetPkgCustomInfo>()
                    .ToClient(Position, block.type, info, RequestId));
        }
    }
}
