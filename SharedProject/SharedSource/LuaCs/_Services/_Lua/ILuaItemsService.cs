using MoonSharp.Interpreter;

namespace Barotrauma.LuaCs;

/// <summary>
/// Service for providing stateful functions and in-memory storage for lua functions 
/// </summary>
public interface ILuaItemsService : ILuaService
{
    public void RegisterLuaComponentTable(string tableIdentifier, Table luaComponentFunctionsTable);
    public void UnregisterLuaComponentTable(string tableIdentifier);
    public bool TryGetLuaComponentTable(string tableIdentifier, out Table luaFunctionsTable);
}
