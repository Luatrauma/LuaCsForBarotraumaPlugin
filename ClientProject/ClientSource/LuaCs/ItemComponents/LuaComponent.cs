using Barotrauma.Items.Components;
using Barotrauma.Networking;
using Microsoft.Xna.Framework.Graphics;

namespace Barotrauma.LuaCs.ItemComponents;

public partial class LuaComponent : IClientSerializable, IServerSerializable
{
    public void ClientEventWrite(IWriteMessage msg, NetEntityEvent.IData extraData = null)
    {
        TryRunLuaMethod(nameof(ClientEventWrite), this, msg, extraData);
    }

    public void ClientEventRead(IReadMessage msg, float sendingTime)
    {
        TryRunLuaMethod(nameof(ClientEventRead), this, msg, sendingTime);
    }
}