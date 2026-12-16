using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using Barotrauma.LuaCs.Events;
using Barotrauma.Networking;
using Barotrauma.Steam;
using HarmonyLib;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using static Barotrauma.ContentPackageManager;

namespace Barotrauma.LuaCs;

[HarmonyPatch]
internal class HarmonyEventPatchesService : ISystem
{
    public bool IsDisposed { get; private set; }
    public FluentResults.Result Reset()
    {
        Unpatch();
        Patch();
        return FluentResults.Result.Ok();
    }

    private static IEventService _eventService;
    private static ILoggerService _loggerService;
    private readonly Harmony Harmony;

    public HarmonyEventPatchesService(IEventService eventService, ILoggerService loggerService)
    {
        _eventService = eventService;
        _loggerService = loggerService;
        Harmony = new Harmony("LuaCsForBarotrauma.Events");
        Patch();
        RegisterVanillaHooks();
    }

    private static void RegisterVanillaHooks()
    {
        Plugin.HookService.RegisterHook<PluginHumanCPRSuccessDelegate>(OnHumanCPRSuccess);
        Plugin.HookService.RegisterHook<PluginHumanCPRFailedDelegate>(OnHumanCPRFailed);
    }

    private static void DeregisterVanillaHooks()
    {
        Plugin.HookService.DeregisterHook<PluginHumanCPRSuccessDelegate>(OnHumanCPRSuccess);
        Plugin.HookService.DeregisterHook<PluginHumanCPRFailedDelegate>(OnHumanCPRFailed);
    }

    private static void OnHumanCPRSuccess(HumanoidAnimController animController, Character target)
    {
        _eventService.PublishEvent<IEventHumanCPRSuccess>(x => x.OnCharacterCPRSuccess(animController, target));
    }

    private static void OnHumanCPRFailed(HumanoidAnimController animController, Character target)
    {
        _eventService.PublishEvent<IEventHumanCPRFailed>(x => x.OnCharacterCPRFailed(animController, target));
    }

    private void Patch()
    {
        this.Harmony?.PatchAll(typeof(HarmonyEventPatchesService));
        this.Harmony?.PatchAll(typeof(ReflectionUtilsPatches));
#if SERVER
        this.Harmony?.PatchAll(typeof(HarmonyEventPatchesService.Patch_StartGame_End));
        this.Harmony?.PatchAll(typeof(HarmonyEventPatchesService.Patch_CreateAIHusk));
#endif
    }

    private void Unpatch()
    {
        this.Harmony?.UnpatchSelf();
    }

    
    [HarmonyPatch(typeof(CoroutineManager), nameof(CoroutineManager.Update)), HarmonyPostfix]
    public static void CoroutineManager_Update_Post()
    {
        _eventService.PublishEvent<IEventUpdate>(x => x.OnUpdate(CoroutineManager.DeltaTime));
        _loggerService.ProcessLogs();
    }

#if CLIENT
    [HarmonyPatch(typeof(GameSession), nameof(GameSession.StartRound), new Type[]
    {
        typeof(LevelData), typeof(bool)
    }), HarmonyPostfix]
    public static void GameSession_StartRound_Post()
    {
        _eventService.PublishEvent<IEventRoundStarted>(x => x.OnRoundStart());
    }

    [HarmonyPatch(typeof(SteamManager), nameof(SteamManager.SetServerListInfo)), HarmonyPrefix]
    public static void SteamManager_SetServerListInfo_Pre(ref object value)
    {
        if (value is not IEnumerable<ContentPackage>
            || EnabledPackages.All.FirstOrDefault(p => p.NameMatches(LuaCsSetup.PackageName)) is not { } luaCs
            || LuaCsSetup.Instance.ReadHideFromServerListSetting(luaCs))
        {
            return;
        }

        value = EnabledPackages.All.Where(p => p.HasMultiplayerSyncedContent || p == luaCs).ToList();
    }
#endif

    [HarmonyPatch(typeof(GameSession), nameof(GameSession.EndRound)), HarmonyPrefix]
    public static void GameSession_EndRound_Pre()
    {
        _eventService.PublishEvent<IEventRoundEnded>(x => x.OnRoundEnd());
    }

    [HarmonyPatch(typeof(GameSession), nameof(GameSession.LoadPreviousSave)), HarmonyPrefix]
    public static void GameSession_LoadPreviousSave_Pre()
    {
        _eventService.PublishEvent<IEventRoundEnded>(x => x.OnRoundEnd());
    }

    [HarmonyPatch(typeof(GameSession), nameof(GameSession.EndMissions)), HarmonyPostfix]
    public static void GameSession_EndMission_Post(GameSession __instance)
    {
        _eventService.PublishEvent<IEventMissionsEnded>(x => x.OnMissionsEnded(__instance.Missions.ToList()));
    }

    [HarmonyPatch(typeof(Screen), nameof(Screen.Select)), HarmonyPostfix]
    public static void Screen_Selected_Post(Screen __instance)
    {
        _eventService.PublishEvent<IEventScreenSelected>(x => x.OnScreenSelected(__instance));
    }

#if CLIENT
    [HarmonyPatch(typeof(MainMenuScreen), "StartGame"), HarmonyPostfix]
    public static void MainMenuScreen_StartGame_Pre(Screen __instance)
    {
        LuaCsSetup.Instance.SetRunState(RunState.Running);
    }

    [HarmonyPatch(typeof(MainMenuScreen), "LoadGame"), HarmonyPostfix]
    public static void MainMenuScreen_LoadGame_Pre(Screen __instance)
    {
        LuaCsSetup.Instance.SetRunState(RunState.Running);
    }

    [HarmonyPatch(typeof(MutableWorkshopMenu), nameof(MutableWorkshopMenu.Apply)), HarmonyPostfix]
    public static void MutableWorkshopMenu_Apply_Post(Screen __instance)
    {
        LuaCsSetup.Instance.PromptCSharpMods(selection => { }, joiningServer: false);
    }

    private static bool _selectingLobbyAfterCsPrompt;

    [HarmonyPatch(typeof(ModDownloadScreen), "RefreshAndSelectLobby"), HarmonyPrefix]
    public static bool ModDownloadScreen_RefreshAndSelectLobby_Pre(ModDownloadScreen __instance)
    {
        if (_selectingLobbyAfterCsPrompt) { return true; }

        if (LuaCsSetup.Instance.CurrentRunState < RunState.LoadedNoExec)
        {
            LuaCsSetup.Instance.SetRunState(RunState.LoadedNoExec);
        }

        LuaCsSetup.Instance.PromptCSharpMods(selection =>
        {
            if (GameMain.Client is null || Screen.Selected != __instance) { return; }

            LuaCsSetup.Instance.CsPromptAnsweredBeforeLobby = true;

            _selectingLobbyAfterCsPrompt = true;

            try
            {
                __instance.RefreshAndSelectLobby();
            }
            finally
            {
                _selectingLobbyAfterCsPrompt = false;
            }
        }, joiningServer: true);

        return false;
    }

#endif

    [HarmonyPatch(typeof(ContentPackageManager.PackageSource), nameof(ContentPackageManager.PackageSource.Refresh)), HarmonyPostfix]
    public static void PackageSource_Refresh_Post()
    {
        _eventService.PublishEvent<IEventAllPackageListChanged>(x => x.OnAllPackageListChanged(ContentPackageManager.CorePackages, ContentPackageManager.RegularPackages));
    }

    [HarmonyPatch(typeof(ContentPackageManager), nameof(ContentPackageManager.Init)), HarmonyPostfix]
    public static void ContentPackageManager_Init_Post()
    {
        _eventService.PublishEvent<IEventAllPackageListChanged>(x => x.OnAllPackageListChanged(ContentPackageManager.CorePackages, ContentPackageManager.RegularPackages));
        _eventService.PublishEvent<IEventEnabledPackageListChanged>(sub => sub.OnEnabledPackageListChanged(EnabledPackages.Core, EnabledPackages.Regular));
    }

    [HarmonyPatch(typeof(ContentPackageManager.EnabledPackages), nameof(ContentPackageManager.EnabledPackages.SetCore)), HarmonyPostfix]
    public static void EnabledPackages_SetCore_Post()
    {
        _eventService.PublishEvent<IEventEnabledPackageListChanged>(sub => sub.OnEnabledPackageListChanged(EnabledPackages.Core, EnabledPackages.Regular));
    }

    [HarmonyPatch(typeof(ContentPackageManager.EnabledPackages), nameof(ContentPackageManager.EnabledPackages.SetRegular)), HarmonyPostfix]
    public static void EnabledPackages_SetRegular_Post()
    {
        _eventService.PublishEvent<IEventEnabledPackageListChanged>(sub => sub.OnEnabledPackageListChanged(EnabledPackages.Core, EnabledPackages.Regular));
    }
    
#if CLIENT
    [HarmonyPatch(typeof(GameClient), "ReadDataMessage"), HarmonyPrefix]
    public static bool GameClient_ReadDataMessage_Pre(IReadMessage inc)
    {
        int prevBitPosition = inc.BitPosition;
        ServerPacketHeader header = (ServerPacketHeader)inc.ReadByte();
        bool? skip = null;
        _eventService.PublishEvent<IEventServerRawNetMessageReceived>(x => skip = x.OnReceivedServerNetMessage(inc, header) ?? skip);

        if (skip == true)
        {
            return false;
        }

        inc.BitPosition = prevBitPosition; // rewind so the game can read the message
        return true;
    }

    [HarmonyPatch(typeof(SubEditorScreen), nameof(SubEditorScreen.Select), new Type[] { }), HarmonyPostfix]
    public static void SubEditorScreen_Selected_Post(Screen __instance)
    {
        _eventService.PublishEvent<IEventScreenSelected>(x => x.OnScreenSelected(__instance));
    }

    [HarmonyPatch(typeof(PlayerInput), nameof(PlayerInput.Update)), HarmonyPrefix]
    public static void PlayerInput_Update_Pre(double deltaTime)
    {
        _eventService.PublishEvent<IEventKeyUpdate>(x => x.OnKeyUpdate(deltaTime));
    }

    [HarmonyPatch(typeof(DebugConsole), "IsCommandPermitted"), HarmonyPrefix]
    public static bool DebugConsole_IsCommandPermitted(Identifier command, ref bool __result)
    {
        DebugConsole.Command c = DebugConsole.FindCommand(command.Value);
        
        if (DebugConsole.Commands.IndexOf(c) >= LuaCsSetup.DebugConsoleCommandVanillaIndex)
        {
            __result = true;
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(GameClient), nameof(GameClient.AddChatMessage)), HarmonyPrefix]
    public static bool GameClient_AddChatMessage_Pre(ChatMessage message)
    {
        bool? should = null;
        _eventService.PublishEvent<IEventChatMessage>(x => should = x.OnChatMessage(message.Text, message.SenderClient, message.Type, message) ?? should);
        return should != true;
    }

    [HarmonyPatch(typeof(ChatBox), nameof(ChatBox.AddMessage)), HarmonyPrefix]
    public static bool ChatBox_AddMessage_Pre(ChatMessage message)
    {
        if (!GameMain.IsSingleplayer) { return true; }

        bool? should = null;
        _eventService.PublishEvent<IEventChatMessage>(x => should = x.OnChatMessage(message.Text, message.SenderClient, message.Type, message) ?? should);
        return should != true;
    }

#elif SERVER
    [HarmonyPatch(typeof(GameServer), "ReadDataMessage"), HarmonyPrefix]
    public static bool GameServer_ReadDataMessage_Pre(NetworkConnection sender, IReadMessage inc)
    {
        int prevBitPosition = inc.BitPosition;
        ClientPacketHeader header = (ClientPacketHeader)inc.ReadByte();

        bool? skip = null;
        _eventService.PublishEvent<IEventClientRawNetMessageReceived>(x => skip = x.OnReceivedClientNetMessage(inc, header, sender) ?? skip);

        if (skip == true)
        {
            return false;
        }

        inc.BitPosition = prevBitPosition; // rewind so the game can read the message
        return true;
    }

    [HarmonyPatch(typeof(GameServer), "OnInitializationComplete"), HarmonyPostfix]
    public static void GameServer_OnInitializationComplete_Post(GameServer __instance)
    {
        Client client = __instance.ConnectedClients.LastOrDefault();
        if (client == null) { return; }
        _eventService.PublishEvent<IEventClientConnected>(x => x.OnClientConnected(client));
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.DisconnectClient), new Type[] { typeof(Client), typeof(PeerDisconnectPacket) }), HarmonyPrefix]
    public static void GameServer_DisconnectClient_Pre(Client client, PeerDisconnectPacket peerDisconnectPacket)
    {
        if (client == null) { return; }

        _eventService.PublishEvent<IEventClientDisconnected>(x => x.OnClientDisconnected(client));
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.AssignJobs)), HarmonyPostfix]
    public static void GameServer_AssignJobs_Post(List<Client> unassigned)
    {
        _eventService.PublishEvent<IEventJobsAssigned>(x => x.OnJobsAssigned(unassigned));
    }

    private static bool _isReadingChatMessage;
    private static ChatMessageType _readChatMessageType;

    [HarmonyPatch(typeof(ChatMessage), nameof(ChatMessage.ServerRead)), HarmonyPrefix]
    public static void ChatMessage_ServerRead_Pre(IReadMessage msg)
    {
        int prevBitPosition = msg.BitPosition;
        msg.ReadUInt16();
        _readChatMessageType = (ChatMessageType)msg.ReadRangedInteger(0, Enum.GetValues(typeof(ChatMessageType)).Length - 1);
        msg.BitPosition = prevBitPosition;
        _isReadingChatMessage = true;
    }

    [HarmonyPatch(typeof(ChatMessage), nameof(ChatMessage.ServerRead)), HarmonyFinalizer]
    public static void ChatMessage_ServerRead_Finalizer()
    {
        _isReadingChatMessage = false;
    }

    [HarmonyPatch(typeof(ChatMessage), nameof(ChatMessage.HandleSpamFilter)), HarmonyPostfix]
    public static void ChatMessage_HandleSpamFilter_Post(Client c, string messageText, ref bool flaggedAsSpam)
    {
        if (!_isReadingChatMessage || flaggedAsSpam) { return; }
        _isReadingChatMessage = false;

        ChatMessageType type = _readChatMessageType;
        bool? should = null;
        _eventService.PublishEvent<IEventChatMessage>(x => should = x.OnChatMessage(messageText, c, type, ChatMessage.Create(c.Name, messageText, type, null, c)) ?? should);
        if (should == true)
        {
            flaggedAsSpam = true;
        }
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.SendChatMessage)), HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> GameServer_SendChatMessage_Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
    {
        var locals = original.GetMethodBody()!.LocalVariables;
        var senderRadio = locals.FirstOrDefault(l => l.LocalType == typeof(WifiComponent));

        var matcher = new CodeMatcher(instructions, generator).MatchStartForward(
            new CodeMatch(OpCodes.Ldarg_0),
            new CodeMatch(ci => ci.operand is MethodInfo { Name: "get_ConnectedClients" }));

        if (matcher.IsInvalid || senderRadio == null || locals[0].LocalType != typeof(string))
        {
            _loggerService.LogError("Failed to create transpiler patch for modifyChatMessage");
            return instructions;
        }

        var labels = matcher.Instruction.ExtractLabels();
        matcher.CreateLabel(out var continueLabel)
            .Insert(
                CodeInstruction.LoadArgument(1), // message
                CodeInstruction.LoadArgument(2), // type
                CodeInstruction.LoadArgument(3), // senderClient
                CodeInstruction.LoadArgument(4), // senderCharacter
                CodeInstruction.LoadArgument(5), // changeType
                CodeInstruction.LoadLocal(0), // senderName
                CodeInstruction.LoadLocal(senderRadio.LocalIndex),
                CodeInstruction.Call(typeof(HarmonyEventPatchesService), nameof(GameServer_ModifyChatMessage)),
                new CodeInstruction(OpCodes.Brfalse, continueLabel),
                new CodeInstruction(OpCodes.Ret))
            .AddLabels(labels);

        return matcher.InstructionEnumeration();
    }

    public static bool GameServer_ModifyChatMessage(string message, ChatMessageType? type, Client senderClient, Character senderCharacter, PlayerConnectionChangeType changeType, string senderName, WifiComponent senderRadio)
    {
        var chatMessage = ChatMessage.Create(senderName, message, type ?? ChatMessageType.Default, senderCharacter, senderClient, changeType);

        bool shouldSkip = false;
        _eventService.PublishEvent<IEventModifyChatMessage>(x =>
        {
            if (x.OnModifyMessagePredicate(chatMessage, senderRadio) is true)
            {
                shouldSkip = true;
            }
        });
        return shouldSkip;
    }

    private static bool _isInsideServerLog;

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.Log)), HarmonyPrefix]
    public static void GameServer_Log_Pre(string line, ServerLog.MessageType messageType)
    {
        if (GameMain.Server == null || !GameMain.Server.ServerSettings.SaveServerLogs) { return; }
        if (_isInsideServerLog) { return; }

        _isInsideServerLog = true;
        try
        {
            _eventService.PublishEvent<IEventServerLog>(x => x.OnServerLog(line, messageType));
        }
        finally
        {
            _isInsideServerLog = false;
        }
    }

    private static bool _isReadingClientNameChange;

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.ReadClientNameChange)), HarmonyPrefix]
    public static void GameServer_ReadClientNameChange_Pre()
    {
        _isReadingClientNameChange = true;
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.ReadClientNameChange)), HarmonyFinalizer]
    public static void GameServer_ReadClientNameChange_Finalizer()
    {
        _isReadingClientNameChange = false;
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.TryChangeClientName)), HarmonyPrefix]
    public static bool GameServer_TryChangeClientName_Pre(GameServer __instance, Client c, string newName, bool clientRenamingSelf, ref bool __result)
    {
        if (!_isReadingClientNameChange || !clientRenamingSelf) { return true; }

        bool? result = null;
        _eventService.PublishEvent<IEventTryClientChangeName>(x => result = x.OnTryClienChangeName(c, newName, c.PreferredJob, c.PreferredTeam) ?? result);
        if (result == null) { return true; }

        __instance.LastClientListUpdateID++;
        __result = result.Value;
        return false;
    }

    [HarmonyPatch(typeof(VoipServer), nameof(VoipServer.CanReceive)), HarmonyPrefix]
    public static bool VoipServer_CanReceive_Pre(Client sender, Client recipient, ref float distanceFactor, ref bool isRadio, ref bool __result)
    {
        if (Screen.Selected != GameMain.GameScreen) { return true; }
        if (sender.Muted) { return true; }

        bool recipientSpectating = recipient.Character == null || recipient.Character.IsDead;
        bool senderSpectating = sender.Character == null || sender.Character.IsDead;
        if (senderSpectating) { return true; }
        if (sender.Character!.SpeechImpediment >= 100.0f) { return true; }
        if (sender.VoipQueue.ForceLocal) { return true; }
        if (!ChatMessage.CanUseRadio(sender.Character, out _)) { return true; }
        if (!recipientSpectating && !ChatMessage.CanUseRadio(recipient.Character, out _)) { return true; }

        bool? canUse = null;
        _eventService.PublishEvent<IEventCanUseVoiceRadio>(x => canUse = x.OnCanUseVoiceRadio(sender, recipient) ?? canUse);
        if (canUse == null) { return true; }

        distanceFactor = 0.0f;
        isRadio = canUse.Value;
        __result = canUse.Value;
        return false;
    }

    private static bool _isCreatingAIHusk;

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.SetClientCharacter)), HarmonyPostfix]
    public static void GameServer_SetClientCharacter_Post(Client client, Character newCharacter)
    {
        if (!_isCreatingAIHusk || client == null || newCharacter == null) { return; }

        _eventService.PublishEvent<IEventClientControlHusk>(x => x.OnClientControlHusk(client, newCharacter));
    }

    [HarmonyPatch(typeof(TraitorManager), nameof(TraitorManager.Update)), HarmonyPrefix]
    public static bool TraitorManager_Update_Pre()
    {
        return !LuaCsSetup.Instance.Game.overrideTraitors;
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.SendDirectChatMessage), new Type[] { typeof(string), typeof(Client), typeof(ChatMessageType) }), HarmonyPrefix]
    public static bool GameServer_SendDirectChatMessage_Pre(string txt)
    {
        return !(LuaCsSetup.Instance.Game.overrideTraitors && txt == TextManager.FormatServerMessage("KilledByTraitorNotification"));
    }

    [HarmonyPatch(typeof(RespawnManager), nameof(RespawnManager.GetClientsToRespawn)), HarmonyPostfix]
    public static void RespawnManager_GetClientsToRespawn_Post(ref IEnumerable<Client> __result)
    {
        if (LuaCsSetup.Instance.Game.overrideRespawnSub)
        {
            __result = Enumerable.Empty<Client>();
        }
    }

    [HarmonyPatch(typeof(RespawnManager), nameof(RespawnManager.ShouldStartRespawnCountdown), new Type[] { typeof(int) }), HarmonyPrefix]
    public static void RespawnManager_ShouldStartRespawnCountdown_Pre(ref int characterToRespawnCount)
    {
        if (LuaCsSetup.Instance.Game.overrideRespawnSub)
        {
            characterToRespawnCount = 0;
        }
    }

    private static bool _isShuttleDispatched;

    [HarmonyPatch(typeof(RespawnManager), nameof(RespawnManager.UpdateWaiting)), HarmonyPrefix]
    public static void RespawnManager_UpdateWaiting_Pre(RespawnManager __instance, RespawnManager.TeamSpecificState teamSpecificState, out Vector2? __state)
    {
        _isShuttleDispatched = false;
        __state = LuaCsSetup.Instance.Game.overrideRespawnSub ? __instance.GetShuttle(teamSpecificState.TeamID)?.Velocity : null;
    }

    [HarmonyPatch(typeof(RespawnManager), nameof(RespawnManager.UpdateWaiting)), HarmonyPostfix]
    public static void RespawnManager_UpdateWaiting_Post(RespawnManager __instance, RespawnManager.TeamSpecificState teamSpecificState, Vector2? __state)
    {
        if (__state == null || _isShuttleDispatched) { return; }

        Submarine shuttle = __instance.GetShuttle(teamSpecificState.TeamID);
        if (shuttle != null)
        {
            shuttle.Velocity = __state.Value;
        }
    }

    [HarmonyPatch(typeof(RespawnManager), nameof(RespawnManager.DispatchShuttle)), HarmonyPostfix]
    public static void RespawnManager_DispatchShuttle_Post(RespawnManager.TeamSpecificState teamSpecificState)
    {
        _isShuttleDispatched = true;

        if (LuaCsSetup.Instance.Game.overrideRespawnSub && teamSpecificState.CurrentState == RespawnManager.State.Transporting)
        {
            teamSpecificState.CurrentState = RespawnManager.State.Waiting;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.SetStun)), HarmonyPrefix]
    public static bool Character_SetStun_Pre(Character __instance, float newStun, bool allowStunDecrease, bool isNetworkMessage)
    {
        if (!LuaCsSetup.Instance.Game.disableDisconnectCharacter || !__instance.ClientDisconnected) { return true; }
        if (newStun != 1.0f || allowStunDecrease || isNetworkMessage) { return true; }

        __instance.KillDisconnectedTimer -= (float)Timing.Step;
        return false;
    }
#endif

    [HarmonyPatch(typeof(Character), nameof(Character.Create), new[] { 
        typeof(CharacterPrefab), 
        typeof(Vector2), 
        typeof(string), 
        typeof(CharacterInfo), 
        typeof(ushort),
        typeof(bool),
        typeof(bool),
        typeof(bool),
        typeof(RagdollParams),
        typeof(bool),
        typeof(bool)
    }), HarmonyPostfix]
    public static void Character_Create_Post(Character __result)
    {
        _eventService.PublishEvent<IEventCharacterCreated>(x => x.OnCharacterCreated(__result));
    }

    [HarmonyPatch(typeof(Character), "KillProjSpecific"), HarmonyPostfix]
    public static void Character_Kill_Post(Character __instance, Affliction causeOfDeathAffliction, CauseOfDeathType causeOfDeath)
    {
        _eventService.PublishEvent<IEventCharacterDeath>(x => x.OnCharacterDeath(__instance, causeOfDeathAffliction, causeOfDeath));
    }

    [HarmonyPatch(typeof(Character), nameof(Character.GiveJobItems)), HarmonyPostfix]
    public static void Character_GiveJobItems_Post(Character __instance, WayPoint spawnPoint, bool isPvPMode)
    {
        _eventService.PublishEvent<IEventGiveCharacterJobItems>(x => x.OnGiveCharacterJobItems(__instance, spawnPoint, isPvPMode));
    }

    [HarmonyPatch(typeof(Character), nameof(Character.DamageLimb)), HarmonyPrefix]
    public static bool Character_DamageLimb_Pre(AttackResult __result, Character __instance, Vector2 worldPosition, Limb hitLimb, IEnumerable<Affliction> afflictions, float stun, bool playSound, Vector2 attackImpulse, Character attacker, float damageMultiplier, bool allowStacking, float penetration, bool shouldImplode, bool ignoreDamageOverlay, bool recalculateVitality)
    {
        AttackResult? result = null;
        _eventService.PublishEvent<IEventCharacterDamageLimb>(x => result = x.OnCharacterDamageLimb(__instance, worldPosition, hitLimb, afflictions, stun, playSound, attackImpulse, attacker, damageMultiplier, allowStacking, penetration, shouldImplode));
        if (result != null)
        {
            __result = (AttackResult)result;
            return false; // skip
        }

        return true;
    }

    [HarmonyPatch(typeof(Affliction), nameof(Affliction.Update)), HarmonyPostfix]
    public static void Affliction_Update_Post(Affliction __instance, CharacterHealth characterHealth, Limb targetLimb, float deltaTime)
    {
        _eventService.PublishEvent<IEventAfflictionUpdate>(x => x.OnAfflictionUpdate(__instance, characterHealth, targetLimb, deltaTime));
    }

    [HarmonyPatch(typeof(Connection), nameof(Connection.SendSignal)), HarmonyPostfix]
    public static void Connection_SendSignal_Post(Connection __instance, Signal signal)
    {
        foreach (var wire in __instance.Wires)
        {
            Connection recipient = wire.OtherConnection(__instance);
            if (recipient == null) { continue; }

            _eventService.PublishEvent<IEventSignalReceived>(x => x.OnSignalReceived(signal, recipient));
            _eventService.Call("signalReceived." + recipient.Item.Prefab.Identifier, signal, recipient);
        }

        foreach (CircuitBoxConnection connection in __instance.CircuitBoxConnections)
        {
            _eventService.PublishEvent<IEventSignalReceived>(x => x.OnSignalReceived(signal, connection.Connection));
            _eventService.Call("signalReceived." + connection.Connection.Item.Prefab.Identifier, signal, connection.Connection);
        }
    }

    [HarmonyPatch(typeof(Item), MethodType.Constructor, new Type[] { typeof(Rectangle), typeof(ItemPrefab), typeof(Submarine), typeof(bool), typeof(ushort) }), HarmonyPostfix]
    public static void Item_Ctor_Post(Item __instance)
    {
        _eventService.PublishEvent<IEventItemCreated>(x => x.OnItemCreated(__instance));
    }

    [HarmonyPatch(typeof(Item), nameof(Item.Remove)), HarmonyPostfix]
    public static void Item_Remove_Post(Item __instance)
    {
        _eventService.PublishEvent<IEventItemRemoved>(x => x.OnItemRemoved(__instance));
    }

    [HarmonyPatch(typeof(Item), nameof(Item.Remove)), HarmonyPostfix]
    public static void Item_ShallowRemove_Post(Item __instance)
    {
        _eventService.PublishEvent<IEventItemRemoved>(x => x.OnItemRemoved(__instance));
    }

    [HarmonyPatch(typeof(Item), nameof(Item.Use)), HarmonyPrefix]
    public static bool Item_Use_Pre(Item __instance, Character user, Limb targetLimb, Entity useTarget)
    {
        if (__instance.RequireAimToUse && (user == null || !user.IsKeyDown(InputType.Aim)))
        {
            return true;
        }

        if (__instance.Condition <= 0.0f) { return true; }

        bool? result = null;
        _eventService.PublishEvent<IEventItemUse>(x => result = x.OnItemUsed(__instance, user, targetLimb, useTarget));
        if (result == true)
        {
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(Item), nameof(Item.SecondaryUse)), HarmonyPrefix]
    public static bool Item_SecondaryUse_Pre(Item __instance, Character character)
    {
        if (__instance.Condition <= 0.0f) { return true; }

        bool? result = null;
        _eventService.PublishEvent<IEventItemSecondaryUse>(x => result = x.OnItemSecondaryUsed(__instance, character));
        if (result == true)
        {
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(Inventory), "PutItem"), HarmonyPrefix]
    public static bool Inventory_PutItem_Prefix(Inventory __instance, Item item, int i, Character user, bool removeItem)
    {
        bool? result = null;
        _eventService.PublishEvent<IEventInventoryPutItem>(x => result = x.OnInventoryPutItem(__instance, item, user, i, removeItem));
        if (result == true)
        {
            return false;
        }

        return true;
    }

    [HarmonyPatch(typeof(Inventory), "TrySwapping"), HarmonyPrefix]
    public static bool Inventory_TrySwapping_Prefix(Inventory __instance, Item item, int index, Character user, bool swapWholeStack, ref bool __result)
    {
        // uncomment when we are plugin
        // if (item?.ParentInventory == null || !__instance.slots[index].Any()) { return false; }
        // if (__instance.slots[index].Items.Any(it => !it.IsInteractable(user))) { return false; }
        if (!__instance.AllowSwappingContainedItems) { return false; }

        bool? result = null;
        _eventService.PublishEvent<IEventInventoryItemSwap>(x => result = x.OnInventoryItemSwap(__instance, item, user, index, swapWholeStack));
        if (result != null)
        {
            __result = (bool)result;
            return false; // skip
        }

        return true;
    }

    [HarmonyPatch(typeof(CharacterHealth), nameof(CharacterHealth.ApplyDamage)), HarmonyPrefix]
    public static bool CharacterHealth_ApplyDamage_Pre(CharacterHealth __instance, Limb hitLimb, AttackResult attackResult, bool allowStacking)
    {
        if (__instance.Unkillable || __instance.Character.GodMode) { return true; }
        if (hitLimb.HealthIndex < 0 || hitLimb.HealthIndex >= __instance.limbHealths.Count) { return true; }

        bool? should = null;
        _eventService.PublishEvent<IEventCharacterApplyDamage>(x => should = x.OnCharacterApplyDamage(__instance, attackResult, hitLimb, allowStacking) ?? should);
        return should != true;
    }

    [HarmonyPatch(typeof(CharacterHealth), nameof(CharacterHealth.AddLimbAffliction), new Type[] { typeof(CharacterHealth.LimbHealth), typeof(Limb), typeof(Affliction), typeof(bool), typeof(bool) }), HarmonyPrefix]
    public static bool CharacterHealth_AddLimbAffliction_Pre(CharacterHealth __instance, CharacterHealth.LimbHealth limbHealth, Affliction newAffliction, bool allowStacking)
    {
        Character character = __instance.Character;
        AfflictionPrefab prefab = newAffliction.Prefab;
        if (character.Params.IsMachine && !prefab.AffectMachines) { return true; }
        if (!__instance.DoesBleed && newAffliction is AfflictionBleeding) { return true; }
        if (!character.NeedsOxygen && prefab == AfflictionPrefab.OxygenLow) { return true; }
        if (character.Params.Health.StunImmunity && prefab.AfflictionType == AfflictionPrefab.StunType)
        {
            if (character.EmpVulnerability <= 0 || __instance.GetAfflictionStrengthByType(AfflictionPrefab.EMPType, allowLimbAfflictions: false) <= 0) { return true; }
        }
        if (character.Params.Health.PoisonImmunity &&
            (prefab.AfflictionType == AfflictionPrefab.PoisonType || prefab.AfflictionType == AfflictionPrefab.ParalysisType)) { return true; }
        if (character.EmpVulnerability <= 0 && prefab.AfflictionType == AfflictionPrefab.EMPType) { return true; }
        if (prefab.TargetSpecies.Any() && !prefab.TargetSpecies.Any(s => s == character.SpeciesName)) { return true; }
        if (character.Params.Health.ImmunityIdentifiers.Contains(newAffliction.Identifier)) { return true; }

        bool? should = null;
        _eventService.PublishEvent<IEventCharacterApplyAffliction>(x => should = x.OnCharacterApplyAffliction(__instance, limbHealth, newAffliction, allowStacking) ?? should);
        return should != true;
    }

    [HarmonyPatch(typeof(Gap), nameof(Gap.UpdateOxygen)), HarmonyPrefix]
    public static bool Gap_UpdateOxygen_Pre(Gap __instance, Hull hull1, Hull hull2)
    {
        if (hull1 == null || hull2 == null) { return true; }
        if (__instance.IsHorizontal &&
            Math.Max(hull1.WorldSurface + hull1.WaveY[hull1.WaveY.Length - 1], hull2.WorldSurface + hull2.WaveY[0]) > __instance.WorldRect.Y)
        {
            return true;
        }

        bool? should = null;
        _eventService.PublishEvent<IEventGapOxygenUpdate>(x => should = x.OnGapOxygenUpdate(__instance, hull1, hull2) ?? should);
        return should != true;
    }

    [HarmonyPatch(typeof(MeleeWeapon), nameof(MeleeWeapon.HandleImpact)), HarmonyPrefix]
    public static void MeleeWeapon_HandleImpact_Pre(MeleeWeapon __instance, FarseerPhysics.Dynamics.Fixture targetFixture)
    {
        FarseerPhysics.Dynamics.Body target = targetFixture.Body;
        if (__instance.User == null || __instance.User.Removed || target == null) { return; }

        _eventService.PublishEvent<IEventMeleeWeaponHandleImpact>(x => x.OnMeleeWeaponHandleImpact(__instance, target));
    }

    private static Ragdoll? _impactRagdoll;
    private static Vector2 _impactPos;
    private static Vector2 _impactVelocity;

    [HarmonyPatch(typeof(Ragdoll), nameof(Ragdoll.ApplyImpact)), HarmonyPrefix]
    public static void Ragdoll_ApplyImpact_Pre(Ragdoll __instance, Vector2 impactPos, Vector2 velocity)
    {
        _impactRagdoll = __instance;
        _impactPos = impactPos;
        _impactVelocity = velocity;
    }

    [HarmonyPatch(typeof(Ragdoll), nameof(Ragdoll.ApplyImpact)), HarmonyFinalizer]
    public static void Ragdoll_ApplyImpact_Finalizer()
    {
        _impactRagdoll = null;
    }

    [HarmonyPatch(typeof(Ragdoll), nameof(Ragdoll.GetImpactDamage)), HarmonyPostfix]
    public static void Ragdoll_GetImpactDamage_Post(Ragdoll __instance, ref float __result)
    {
        if (_impactRagdoll != __instance) { return; }

        Character character = __instance.character;
        Vector2 impactPos = FarseerPhysics.ConvertUnits.ToDisplayUnits(_impactPos);
        if (character.Submarine != null) { impactPos += character.Submarine.Position; }

        float impactDamage = __result;
        Vector2 velocity = _impactVelocity;
        float? should = null;
        _eventService.PublishEvent<IEventChangeFallDamage>(x => should = x.OnChangeFallDamage(impactDamage, character, impactPos, velocity) ?? should);
        if (should != null)
        {
            __result = should.Value;
        }
    }

    [HarmonyPatch(typeof(WifiComponent), nameof(WifiComponent.TransmitSignal)), HarmonyPrefix]
    public static bool WifiComponent_TransmitSignal_Pre(WifiComponent __instance, Signal signal, bool sentFromChat)
    {
        bool? should = null;
        _eventService.PublishEvent<IEventWifiSignalTransmitted>(x => should = x.OnWifiSignalTransmitted(__instance, signal, sentFromChat) ?? should);
        return should != true;
    }

    [HarmonyPatch(typeof(StatusEffect), nameof(StatusEffect.Apply), new Type[] { typeof(float), typeof(Entity), typeof(IReadOnlyList<ISerializableEntity>), typeof(Vector2?) }), HarmonyPrefix]
    public static bool StatusEffect_Apply_Pre(StatusEffect __instance, float deltaTime, Entity entity, IReadOnlyList<ISerializableEntity> targets, Vector2? worldPosition)
    {
        if (entity is not (Item or Character)) { return true; }

        if (__instance.Disabled) { return true; }

        if (__instance.lifeTime > 0 && !(__instance.lifeTimer - deltaTime > 0)) 
        { 
            return true; 
        }

        if (entity != null && __instance.Interval > 0.0f)
        {
            bool waitForInterval = __instance.intervalTimers != null
                ? __instance.intervalTimers.TryGetValue(entity, out float intervalTimer) && intervalTimer - deltaTime > 0.0f
                : __instance.RandomizeInitialInterval;

            if (waitForInterval) 
            { 
                return true; 
            }
        }

        string hookName = entity is Item item
            ? "statusEffect.apply." + item.Prefab.Identifier
            : "statusEffect.apply." + ((Character)entity!).SpeciesName;

        if (_eventService.Call<bool?>(hookName, __instance, deltaTime, entity, targets, worldPosition!) != true) 
        { 
            return true; 
        }

        if (__instance.lifeTime > 0) 
        { 
            __instance.lifeTimer -= deltaTime; 
        }

        __instance.ShouldWaitForInterval(entity, deltaTime);

        return false;
    }

    [HarmonyPatch(typeof(Deconstructor), nameof(Deconstructor.ProcessItem)), HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Deconstructor_ProcessItem_Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var matcher = new CodeMatcher(instructions, generator).MatchStartForward(
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(ci => ci.opcode == OpCodes.Ldfld && ((FieldInfo)ci.operand).Name == "targetItem"),
            new CodeMatch(ci => ci.Calls(AccessTools.PropertyGetter(typeof(Item), nameof(Item.AllowDeconstruct)))),
            new CodeMatch(ci => ci.IsLdloc()),
            new CodeMatch(ci => ci.opcode == OpCodes.Ldfld && ((FieldInfo)ci.operand).Name == "allowRemove"));

        if (matcher.IsInvalid)
        {
            _loggerService.LogError("Couldn't find where to insert the item.deconstructed hook in Deconstructor.ProcessItem, the hook won't be called.");
            return matcher.InstructionEnumeration();
        }

        CodeInstruction[] loadTargetItem = { matcher.InstructionAt(0).Clone(), matcher.InstructionAt(1).Clone() };
        CodeInstruction[] loadAllowRemove = { matcher.InstructionAt(3).Clone(), matcher.InstructionAt(4).Clone() };

        var labels = matcher.Instruction.ExtractLabels();
        var continueLabel = generator.DefineLabel();
        matcher.Instruction.labels.Add(continueLabel);

        matcher.Insert(
            new CodeInstruction(OpCodes.Ldarg_0).WithLabels(labels),
            loadTargetItem[0], loadTargetItem[1],
            loadAllowRemove[0], loadAllowRemove[1],
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(HarmonyEventPatchesService), nameof(Deconstructor_ItemDeconstructed))),
            new CodeInstruction(OpCodes.Brfalse, continueLabel),
            new CodeInstruction(OpCodes.Ret));

        return matcher.InstructionEnumeration();
    }

    public static bool Deconstructor_ItemDeconstructed(Deconstructor deconstructor, Item item, bool allowRemove)
    {
        bool? should = null;
        _eventService.PublishEvent<IEventItemDeconstructed>(x => should = x.OnItemDeconstructed(item, deconstructor, deconstructor.user, allowRemove) ?? should);
        return should == true;
    }

    public void Dispose()
    {
        IsDisposed = true;
        this.Harmony?.UnpatchSelf();
        DeregisterVanillaHooks();
    }

#if SERVER
    [HarmonyPatch]
    class Patch_StartGame_End
    {
        static MethodBase TargetMethod()
        {
            var original = AccessTools.Method(
                typeof(GameServer),
                "StartGame"
            );

            return AccessTools.EnumeratorMoveNext(original);
        }

        [HarmonyPostfix]
        static void Postfix(object __instance, bool __result)
        {
            if (!__result) { return; }

            var enumerator = __instance as IEnumerator<CoroutineStatus>;
            if (enumerator == null) { return; }

            if (enumerator.Current == CoroutineStatus.Success)
            {
                _eventService.PublishEvent<IEventRoundStarted>(x => x.OnRoundStart());
            }
        }
    }

    [HarmonyPatch]
    class Patch_CreateAIHusk
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(AfflictionHusk), nameof(AfflictionHusk.CreateAIHusk)));
        }

        [HarmonyPrefix]
        static void Prefix()
        {
            _isCreatingAIHusk = true;
        }

        [HarmonyFinalizer]
        static void Finalizer()
        {
            _isCreatingAIHusk = false;
        }
    }
#endif
}
