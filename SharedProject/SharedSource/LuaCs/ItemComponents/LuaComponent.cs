using System.Collections.Concurrent;
using System.Xml.Linq;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MoonSharp.Interpreter;

namespace Barotrauma.LuaCs.ItemComponents;

public partial class LuaComponent : PowerContainer
{
    private readonly ILuaScriptManagementService _luaScriptManagementService;
    private readonly ILoggerService _loggerService;
    
    public readonly ConcurrentDictionary<string, object> LocalData = new();
    protected readonly ConcurrentDictionary<string, object> _luaFunctionsCache = new();
    
    [Editable, Serialize(null, IsPropertySaveable.No, "Fully qualified lua table name containing the functions ")]
    public string LuaCodeTableId { get; protected set; }
    
    public LuaComponent(Item item, ContentXElement element) : base(item, element)
    {
        _luaScriptManagementService = LuaCsSetup.Instance.LuaScriptManagementService;
        _loggerService = LuaCsSetup.Instance.Logger;

        item.IsActive = TryLoadCodeTable();

        
        bool TryLoadCodeTable()
        {
            if (LuaCodeTableId.IsNullOrWhiteSpace())
            {
                LuaCodeTableId = element.GetAttributeString("LuaCodeTableId", string.Empty);
                if (LuaCodeTableId.IsNullOrWhiteSpace())
                {
                    _loggerService.LogError($"{nameof(LuaComponent)}: Unable to load 'LuaCodeTableId' (XML attribute), cannot be null or whitespace.");
                    return false;
                }
            }

            if (!_luaScriptManagementService.TryGetLuaComponentTable(LuaCodeTableId, out var funcTable))
            {
                return false;
            }

            foreach (var funcData in funcTable.Pairs)   
            {
                try
                {
                    if (funcData.Key.String is {} funcName && !funcName.IsNullOrWhiteSpace() && funcData.Value != null)
                    {
                        _luaFunctionsCache[funcName] = funcData.Value;
                    }
                }
                catch (Exception e)
                {
                    _loggerService.LogError(e.Message);
                }
            }

            return !_luaFunctionsCache.IsEmpty;
        }
    }

    protected T? TryRunLuaFunc<T>(string funcName, params object[] args)
    {
        if (_luaFunctionsCache.TryGetValue(funcName, out var func))
        {
            var res = _luaScriptManagementService.CallFunctionSafe(func, args);
            if (res is T r)
            {
                return r;
            }
        }
        return default;
    }
    
    protected void TryRunLuaMethod(string funcName, params object[] args)
    {
        if (_luaFunctionsCache.TryGetValue(funcName, out var func))
        {
            _luaScriptManagementService.CallFunctionSafe(func, args);
        }
    }

    #region ITEM_COMPONENT

    #if CLIENT
    public override bool ShouldDrawHUDComponentSpecific(Character character)
    {
        var orig = base.ShouldDrawHUDComponentSpecific(character);
        if (TryRunLuaFunc<bool?>(nameof(ShouldDrawHUDComponentSpecific), this, orig, character) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void DrawHUD(SpriteBatch spriteBatch, Character character)
    {
        base.DrawHUD(spriteBatch, character);
        TryRunLuaMethod(nameof(DrawHUD), this, spriteBatch, character);
    }

    public override void AddToGUIUpdateList(int order = 0)
    {
        base.AddToGUIUpdateList(order);
        TryRunLuaMethod(nameof(AddToGUIUpdateList), this, order);
    }

    public override void UpdateHUDComponentSpecific(Character character, float deltaTime, Camera cam)
    {
        base.UpdateHUDComponentSpecific(character, deltaTime, cam);
        TryRunLuaMethod(nameof(UpdateHUDComponentSpecific), this, character, deltaTime, cam);
    }

    public override void UpdateEditing(float deltaTime)
    {
        base.UpdateEditing(deltaTime);
        TryRunLuaMethod(nameof(UpdateEditing), this, deltaTime);
    }

    public override void CreateEditingHUD(SerializableEntityEditor editor)
    {
        base.CreateEditingHUD(editor);
        TryRunLuaMethod(nameof(CreateEditingHUD), this, editor);
    }

    public override IEnumerable<Item> GetEquippedItemHighlights(Character character)
    {
        var orig = base.GetEquippedItemHighlights(character);
        if (TryRunLuaFunc<IEnumerable<Item>>(nameof(GetEquippedItemHighlights), this, orig, character) is {} resLua)
        {
            return resLua;
        }

        return orig;
    }

    public override bool ShouldAllowEquippedInteraction(Character character)
    {
        var orig = base.ShouldAllowEquippedInteraction(character);
        if (TryRunLuaFunc<bool?>(nameof(ShouldAllowEquippedInteraction), this, orig, character) is {} resLua)
        {
            return resLua;
        }

        return orig;
    }

    public override void CreateGUI()
    {
        base.CreateGUI();
        TryRunLuaMethod(nameof(CreateGUI), this);
    }

    public override void OnResolutionChanged()
    {
        base.OnResolutionChanged();
        TryRunLuaMethod(nameof(OnResolutionChanged), this);
    }

    public override void OnPlayerSkillsChanged()
    {
        base.OnPlayerSkillsChanged();
        TryRunLuaMethod(nameof(OnPlayerSkillsChanged), this);
    }

    public override void AddTooltipInfo(ref LocalizedString name, ref LocalizedString description)
    {
        base.AddTooltipInfo(ref name, ref description);
        TryRunLuaMethod(nameof(AddTooltipInfo), this, name, description);
    }
#endif
    
    public override void SetDisabled(bool isDisabled)
    {
        base.SetDisabled(isDisabled);
        TryRunLuaMethod(nameof(SetDisabled), this, isDisabled);
    }

    public override void AttemptToFreeHands(Item itemToEquip, bool force = false)
    {
        base.AttemptToFreeHands(itemToEquip, force);
        TryRunLuaMethod(nameof(AttemptToFreeHands), this, itemToEquip, force);
    }

    public override void Move(Vector2 amount, bool ignoreContacts = false)
    {
        base.Move(amount, ignoreContacts);
        TryRunLuaMethod(nameof(Move), this, amount, ignoreContacts);
    }

    public override bool Pick(Character picker)
    {
        var orig = base.Pick(picker);
        if (TryRunLuaFunc<bool?>(nameof(Pick), this, orig, picker) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override bool Select(Character character)
    {
        var orig = base.Select(character);
        if (TryRunLuaFunc<bool?>(nameof(Select), this, orig, character) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void Drop(Character dropper, bool setTransform = true)
    {
        base.Drop(dropper, setTransform);
        TryRunLuaMethod(nameof(Drop), this, dropper, setTransform);
    }

    public override bool CrewAIOperate(float deltaTime, Character character, AIObjectiveOperateItem objective)
    {
        var orig = base.CrewAIOperate(deltaTime, character, objective);
        if (TryRunLuaFunc<bool?>(nameof(CrewAIOperate), this, orig, deltaTime, character, objective) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void Update(float deltaTime, Camera cam)
    {
        base.Update(deltaTime, cam);
        TryRunLuaMethod(nameof(Update), this, deltaTime, cam);
    }

    public override void UpdateBroken(float deltaTime, Camera cam)
    {
        base.UpdateBroken(deltaTime, cam);
        TryRunLuaMethod(nameof(UpdateBroken), this, deltaTime, cam);
    }

    public override bool Use(float deltaTime, Character character = null)
    {
        var orig = base.Use(deltaTime, character);
        if (TryRunLuaFunc<bool?>(nameof(Use), this, orig, deltaTime, character) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override bool SecondaryUse(float deltaTime, Character character = null)
    {
        var orig = base.SecondaryUse(deltaTime, character);
        if (TryRunLuaFunc<bool?>(nameof(SecondaryUse), this, orig, deltaTime, character) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void Equip(Character character)
    {
        base.Equip(character);
        TryRunLuaMethod(nameof(Equip), this, character);
    }

    public override void Unequip(Character character)
    {
        base.Unequip(character);
        TryRunLuaMethod(nameof(Unequip), this, character);
    }

    public override bool BypassNonInteractableItem(Character character, Item item)
    {
        var orig = base.BypassNonInteractableItem(character, item);
        if (TryRunLuaFunc<bool?>(nameof(BypassNonInteractableItem), this, orig, character, item) is { } resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void ReceiveSignal(Signal signal, Connection connection)
    {
        base.ReceiveSignal(signal, connection);
        TryRunLuaMethod(nameof(ReceiveSignal), this, signal, connection);
    }

    public override bool Combine(Item item, Character user)
    {
        var orig = base.Combine(item, user);
        if (TryRunLuaFunc<bool?>(nameof(Combine), this, orig, item, user) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void ShallowRemoveComponentSpecific()
    {
        base.ShallowRemoveComponentSpecific();
        TryRunLuaMethod(nameof(ShallowRemoveComponentSpecific), this);
    }

    public override void RemoveComponentSpecific()
    {
        base.RemoveComponentSpecific();
        TryRunLuaMethod(nameof(RemoveComponentSpecific), this);
    }

    public override float GetSkillMultiplier()
    {
        var orig = base.GetSkillMultiplier();
        if (TryRunLuaFunc<float?>(nameof(GetSkillMultiplier), this, orig) is { } resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void FlipX(bool relativeToSub)
    {
        base.FlipX(relativeToSub);
        TryRunLuaMethod(nameof(FlipX), this, relativeToSub);
    }

    public override void FlipY(bool relativeToSub)
    {
        base.FlipY(relativeToSub);
        TryRunLuaMethod(nameof(FlipY), this, relativeToSub);
    }

    public override bool HasAccess(Character character)
    {
        var orig = base.HasAccess(character);
        if (TryRunLuaFunc<bool?>(nameof(HasAccess), this, orig, character) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override bool HasRequiredItems(Character character, bool addMessage, LocalizedString msg = null)
    {
        var orig = base.HasRequiredItems(character, addMessage, msg);
        if (TryRunLuaFunc<bool?>(nameof(HasRequiredItems), this, orig, character, addMessage, msg) is {} resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override void Load(ContentXElement componentElement, bool usePrefabValues, IdRemap idRemap, bool isItemSwap)
    {
        base.Load(componentElement, usePrefabValues, idRemap, isItemSwap);
        TryRunLuaMethod(nameof(Load), this, componentElement, usePrefabValues, idRemap, isItemSwap);
    }

    public override void OnMapLoaded()
    {
        base.OnMapLoaded();
        TryRunLuaMethod(nameof(OnMapLoaded), this);
    }

    public override void OnItemLoaded()
    {
        base.OnItemLoaded();
        TryRunLuaMethod(nameof(OnItemLoaded), this);
    }

    public override void OnLoadCharacterInventory(Character character)
    {
        base.OnLoadCharacterInventory(character);
        TryRunLuaMethod(nameof(OnLoadCharacterInventory), this, character); 
    }

    public override void Clone(ItemComponent original)
    {
        base.Clone(original);
        TryRunLuaMethod(nameof(Clone), this, original);
    }

    public override void OnScaleChanged()
    {
        base.OnScaleChanged();
        TryRunLuaMethod(nameof(OnScaleChanged), this);
    }

    public override void OnItemBroken()
    {
        base.OnItemBroken();
        TryRunLuaMethod(nameof(OnItemBroken), this);
    }

    public override void OnInventoryChanged()
    {
        base.OnInventoryChanged();
        TryRunLuaMethod(nameof(OnInventoryChanged), this);
    }

    public override XElement Save(XElement parentElement)
    {
        var orig = base.Save(parentElement);
        if (TryRunLuaFunc<XElement>(nameof(Save), this, orig, parentElement) is { } resLua)
        {
            return resLua;
        }

        return orig;
    }

    public override void Reset()
    {
        base.Reset();
        TryRunLuaMethod(nameof(Reset), this);
    }

    public override void ParseMsg()
    {
        base.ParseMsg();
        TryRunLuaMethod(nameof(ParseMsg), this);
    }

    public override bool ValidateEventData(NetEntityEvent.IData data)
    {
        var orig = base.ValidateEventData(data);
        if (TryRunLuaFunc<bool?>(nameof(ValidateEventData), this, orig, data) is { } resLua)
        {
            return resLua;
        }

        return orig;
    }

    #endregion


    #region POWER_CONTAINER

    public override float GetCurrentPowerConsumption(Connection connection = null)
    {
        var orig = base.GetCurrentPowerConsumption(connection);
        if (TryRunLuaFunc<float?>(nameof(GetCurrentPowerConsumption), this, orig, connection) is { } resLua)
        {
            return resLua;
        }
        return orig;
    }

    public override PowerRange MinMaxPowerOut(Connection connection, float load = 0)
    {
        var orig = base.MinMaxPowerOut(connection, load);
        if (TryRunLuaFunc<PowerRange?>(nameof(MinMaxPowerOut), this, orig, connection, load) is { } resLua)
        {
            return resLua;
        }

        return orig;
    }

    public override float GetConnectionPowerOut(Connection connection, float power, PowerRange minMaxPower, float load)
    {
        var orig = base.GetConnectionPowerOut(connection, power, minMaxPower, load);
        if (TryRunLuaFunc<float?>(nameof(GetConnectionPowerOut), this, orig, connection, power, minMaxPower, load) is { } resLua)
        {
            return resLua;
        }

        return orig;
    }

    public override void GridResolved(Connection conn)
    {
        base.GridResolved(conn);
        TryRunLuaMethod(nameof(GridResolved), this, conn);
    }

    #endregion
}