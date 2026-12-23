using Barotrauma.Networking;

namespace Barotrauma.LuaCs.ItemComponents;

public partial class LuaComponent : IClientSerializable, IServerSerializable
{
    public void ServerEventRead(IReadMessage msg, Client c)
    {
        TryRunLuaMethod(nameof(ServerEventRead), this, msg, c);
    }

    public void ServerEventWrite(IWriteMessage msg, Client c, NetEntityEvent.IData extraData = null)
    {
        TryRunLuaMethod(nameof(ServerEventWrite), this, msg, c, extraData);
    }
}