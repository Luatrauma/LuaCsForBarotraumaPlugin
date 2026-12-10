using Barotrauma.CharacterEditor;
using Barotrauma.Extensions;
using Barotrauma.LuaCs;
using Barotrauma.LuaCs.Data;
using Barotrauma.Networking;
using Barotrauma.Steam;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using static System.Collections.Specialized.BitVector32;

// ReSharper disable ObjectCreationAsStatement

namespace Barotrauma
{
    partial class LuaCsSetup
    {
        private static readonly string ApprovedCsModsFilePath = Path.GetFullPath("Data/ApprovedCsMods.xml");

        internal bool CsPromptAnsweredBeforeLobby { get; set; }

        public void PromptCSharpMods(Action<bool> onSelection, bool joiningServer)
        {
            ImmutableArray<ContentPackage> contentPackages = PackageManagementService.GetLoadedUnrestrictedPackages()
                .Where(p => p.Name != PackageName)
                .ToImmutableArray();

            if (_csRunPolicy?.Value is "Disabled")
            {
                IsCsEnabledForSession = false;
                onSelection(false);
                return;
            }

            if (contentPackages.None())
            {
                onSelection(true);
                return;
            }

            Dictionary<ContentPackage, string> packageHashes = contentPackages.ToDictionary(p => p, ComputePackageHash);
            Dictionary<string, string> approvedHashes = LoadApprovedCsHashes();

            bool IsApproved(ContentPackage package) => packageHashes[package] is { } hash && approvedHashes.TryGetValue(package.Name, out string? approvedHash) && approvedHash == hash;

            if (contentPackages.All(IsApproved))
            {
                IsCsEnabledForSession = true;
                onSelection(true);
                return;
            }

            GUIMessageBox messageBox = new GUIMessageBox(
                TextManager.Get("warning"),
                relativeSize: new Vector2(0.33f, 0.6f),
                minSize: new Point(500, 550),
                text: string.Empty,
                buttons: []);

            GUILayoutGroup msgBoxLayout = new GUILayoutGroup(new RectTransform(new Vector2(1f, 0.75f), messageBox.Content.RectTransform), isHorizontal: false, childAnchor: Anchor.TopCenter)
            {
                RelativeSpacing = 0.01f,
                Stretch = true
            };

            string headerText = joiningServer
                ? "The server you are joining uses mods that contain C# code:"
                : "The following mods contain C# code:";
            new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.0f), msgBoxLayout.RectTransform), headerText,
                font: GUIStyle.SubHeadingFont, wrap: true, textAlignment: Alignment.Center)
            {
                TextColor = GUIStyle.Red
            };

            GUIListBox packageListBox = new GUIListBox(new RectTransform(new Vector2(1.0f, 0.4f), msgBoxLayout.RectTransform))
            {
                CurrentSelectMode = GUIListBox.SelectMode.None
            };

            foreach (ContentPackage package in contentPackages.OrderBy(IsApproved))
            {
                CreatePackageEntry(package);
            }

            new GUITextBlock(new RectTransform(new Vector2(1.0f, 0f), msgBoxLayout.RectTransform), TextManager.Get("codemodwarning.body"), wrap: true);

            for (int i = 1; i <= 3; i++)
            {
                new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.0f), msgBoxLayout.RectTransform), TextManager.Get($"codemodwarning.risks.{i}"));
            }

            new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.0f), msgBoxLayout.RectTransform), TextManager.Get("codemodwarning.footer"), wrap: true);

            GUILayoutGroup buttonLayout = new GUILayoutGroup(new RectTransform(new Vector2(1f, 0.25f), messageBox.Content.RectTransform, Anchor.BottomCenter), isHorizontal: false, childAnchor: Anchor.TopCenter);

            new GUIButton(new RectTransform(new Vector2(0.8f, 0.0f), buttonLayout.RectTransform), TextManager.Get("codemodwarning.accept"))
            {
                TextBlock = { AutoScaleHorizontal = true },
                OnClicked = (btn, userdata) =>
                {
                    IsCsEnabledForSession = true;
                    SaveApprovedCsHashes(packageHashes);
                    onSelection(true);
                    messageBox.Close();
                    return true;
                }
            };

            new GUIButton(new RectTransform(new Vector2(0.8f, 0.0f), buttonLayout.RectTransform), TextManager.Get("cancel"))
            {
                OnClicked = (btn, userdata) =>
                {
                    IsCsEnabledForSession = false;
                    onSelection(false);
                    messageBox.Close();
                    return true;
                }
            };

            GUIImage warningIcon = new GUIImage(new RectTransform(new Vector2(0.15f), messageBox.InnerFrame.RectTransform, scaleBasis: ScaleBasis.BothHeight, anchor: Anchor.TopRight, pivot: Pivot.Center), style: "CommandShortcutNode")
            {
                IgnoreLayoutGroups = true,
                Color = GUIStyle.Red
            };

            float blinkTimer = 0f;
            new GUICustomComponent(new RectTransform(Vector2.Zero, messageBox.InnerFrame.RectTransform), onUpdate: (deltaTime, component) =>
            {
                blinkTimer += deltaTime;
                if (blinkTimer > 1.0f) { blinkTimer = 0.0f; }
                warningIcon.Color = blinkTimer < 0.75f ? GUIStyle.Red : Color.Transparent;
            })
            {
                IgnoreLayoutGroups = true
            };

            void CreatePackageEntry(ContentPackage package)
            {
                GUIFrame packageFrame = new GUIFrame(new RectTransform(new Vector2(1.0f, 0.25f), packageListBox.Content.RectTransform), style: "ListBoxElement");

                GUILayoutGroup packageLayout = new GUILayoutGroup(new RectTransform(new Vector2(0.95f, 1f), packageFrame.RectTransform, Anchor.Center), isHorizontal: true, childAnchor: Anchor.CenterLeft)
                {
                    RelativeSpacing = 0.01f,
                    Stretch = true
                };

                GUIButton warningButton = null;
                string warningTooltip = null;
                if (!IsApproved(package))
                {
                    warningTooltip = approvedHashes.ContainsKey(package.Name)
                        ? "‖color:gui.red‖This mod's files have changed since you last approved it!‖end‖"
                        : "‖color:gui.red‖You haven't approved this mod before!‖end‖";
                    warningButton = new GUIButton(new RectTransform(Vector2.One, packageLayout.RectTransform, scaleBasis: ScaleBasis.BothHeight), string.Empty, style: "CodeModModifiedWarningIcon")
                    {
                        Enabled = false,
                        ToolTip = RichString.Rich(warningTooltip)
                    };
                }

                new GUITextBlock(new RectTransform(new Vector2(0.5f, 1f), packageLayout.RectTransform), package.Name)
                {
                    ToolTip = package.Dir
                };

                var subscriberCount = new GUITextBlock(new RectTransform(new Vector2(0.2f, 1f), packageLayout.RectTransform), string.Empty)
                {
                    OverflowClip = true,
                    TextColor = GUIStyle.Blue,
                    TextAlignment = Alignment.CenterLeft
                };

                var workshopButton = new GUIButton(new RectTransform(new Vector2(0.0f, 1.0f), packageLayout.RectTransform), style: "GUIButtonSmall", text: TextManager.Get("steamworkshopbutton"))
                {
                    Enabled = false
                };
                workshopButton.RectTransform.MinSize = new Point((int)workshopButton.TextBlock.TextSize.X + GUI.IntScale(10), 0);

                var openFolderButton = new GUIButton(new RectTransform(new Vector2(0.0f, 1.0f), packageLayout.RectTransform), style: "GUIButtonSmall", text: TextManager.Get("codemodwarning.openfolder"))
                {
                    ToolTip = TextManager.Get("codemodwarning.openfoldertooltip"),
                    OnClicked = (btn, userdata) =>
                    {
                        if (string.IsNullOrEmpty(package.Dir)) { return false; }
                        ToolBox.OpenFileWithShell(package.Dir);
                        return true;
                    }
                };
                openFolderButton.RectTransform.MinSize = new Point((int)openFolderButton.TextBlock.TextSize.X + GUI.IntScale(10), 0);

                package.TryFetchUgcItem(() =>
                {
                    if (!package.UgcItem.TryUnwrap(out Steamworks.Ugc.Item item)) { return; }

                    workshopButton.Enabled = true;
                    workshopButton.OnClicked = (btn, userdata) =>
                    {
                        SteamManager.OverlayCustomUrl(SteamWorkshopId.ToWorkshopURL(item.Id.ToString()));
                        return true;
                    };

                    subscriberCount.Text = ToolBox.FormatCompactNumber((long)item.NumSubscriptions);
                    subscriberCount.ToolTip = TextManager.GetWithVariable("WorkshopSubscriberCount.ToolTip", "[subscribercount]", item.NumSubscriptions.ToString());
                    var subscriberIcon = new GUIImage(new RectTransform(new Vector2(0.2f, 1f), subscriberCount.RectTransform, Anchor.CenterLeft), "GUIStarIconBright")
                    {
                        CanBeFocused = false
                    };
                    subscriberCount.TextOffset = new Vector2(subscriberIcon.Rect.Width, GUI.IntScale(2f));

                    if (warningButton != null)
                    {
                        warningButton.Enabled = true;
                        warningButton.ToolTip = RichString.Rich($"{warningTooltip}\n\n{TextManager.Get("codemodwarning.workshopchangelog")}");
                        warningButton.OnClicked = (btn, userdata) =>
                        {
                            SteamManager.OverlayCustomUrl(item.ChangelogUrl);
                            return true;
                        };
                    }
                });
            }
        }


        private string ComputePackageHash(ContentPackage package)
        {
            var result = PackageManagementService.ComputePackageHash(package);
            if (result.IsFailed)
            {
                Logger.LogResults(result.ToResult());
                return null;
            }
            return result.Value;
        }

        private Dictionary<string, string> LoadApprovedCsHashes()
        {
            var result = new Dictionary<string, string>();
            var storage = _servicesProvider.GetService<IStorageService>();
            if (storage?.TryLoadXml(ApprovedCsModsFilePath) is not { IsSuccess: true } doc || doc.Value.Root is not { } root)
            {
                return result;
            }

            foreach (var element in root.Elements("Package"))
            {
                string name = element.GetAttributeString("name", null);
                string hash = element.GetAttributeString("hash", null);
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(hash))
                {
                    result[name] = hash;
                }
            }
            return result;
        }

        private void SaveApprovedCsHashes(Dictionary<ContentPackage, string> packageHashes)
        {
            var storage = _servicesProvider.GetService<IStorageService>();
            if (storage is null) { return; }

            XElement root =
                storage.TryLoadXml(ApprovedCsModsFilePath) is { IsSuccess: true } doc && doc.Value.Root is { } existing
                    ? existing
                    : new XElement("ApprovedCsMods");

            foreach (var (package, hash) in packageHashes)
            {
                if (hash is null) { continue; }

                root.Elements("Package")
                    .Where(e => string.Equals(e.GetAttributeString("name", null), package.Name))
                    .ToList()
                    .ForEach(e => e.Remove());

                root.Add(new XElement("Package",
                    new XAttribute("name", package.Name),
                    new XAttribute("hash", hash)));
            }

            Logger.LogResults(storage.TrySaveXml(ApprovedCsModsFilePath, new XDocument(root)));
        }

        private void SetupServicesProviderClient(IServicesProvider serviceProvider)
        {
            serviceProvider.RegisterServiceType<IUIStylesService, UIStylesService>(ServiceLifetime.Singleton);
            // supplied via factory
            //serviceProvider.RegisterServiceType<IUIStylesCollection, UIStylesCollection>(ServiceLifetime.Transient);
            serviceProvider.RegisterServiceType<IParserServiceAsync<ResourceParserInfo, IStylesResourceInfo>, ModConfigFileParserService>(ServiceLifetime.Transient);
            serviceProvider.RegisterServiceType<IUIStylesCollection.IFactory, UIStylesCollection.Factory>(ServiceLifetime.Transient);
            serviceProvider.RegisterServiceType<ISettingsMenuSystem, SettingsMenuSystem>(ServiceLifetime.Singleton);
        }

        partial void OnConfigsLoaded()
        {
            _servicesProvider.GetService<ISettingsMenuSystem>()?.RefreshOpenSettingsMenu();
        }

        /// <summary>
        /// Handles changes in game states tracked by screen changes.
        /// </summary>
        /// <param name="screen">The new game screen.</param>
        public partial void OnScreenSelected(Screen screen)
        {
            /*Note: This logic needs to be run after the triggering event so that recursion scenarios (ie. resetting the EventService)
             do not occur, so we delay it by one game tick.*/
            CoroutineManager.Invoke(() =>
            {
                switch (screen)
                {
                    // menus and navigation states
                    case MainMenuScreen:
                    case ModDownloadScreen:
                    case ServerListScreen:
                        SetRunState(RunState.Unloaded);
                        SetRunState(RunState.LoadedNoExec);
                        break;
                    // running lobby or editor states
                    case CampaignEndScreen:
                    case CharacterEditorScreen:
                    case EventEditorScreen:
                    case GameScreen:
                    case LevelEditorScreen:
                    case NetLobbyScreen:
                    case ParticleEditorScreen:
                    case RoundSummaryScreen:
                    case SpriteEditorScreen:
                    case SubEditorScreen:
                    case TestScreen: // notes: TestScreen is a Linux edge case editor screen and is deprecated.

                        if (screen is NetLobbyScreen && CsPromptAnsweredBeforeLobby)
                        {
                            CsPromptAnsweredBeforeLobby = false;
                            SetRunState(RunState.Running);
                        }
                        else if (screen is NetLobbyScreen && CurrentRunState != RunState.Running && GameMain.Client?.ClientPeer is not P2POwnerPeer)
                        {
                            PromptCSharpMods(selection =>
                            {
                                SetRunState(RunState.Running);
                            }, joiningServer: true);
                        }
                        else
                        {
                            SetRunState(RunState.Running);
                        }
                        break;
                    default:
                        Logger.LogError(
                            $"{nameof(LuaCsSetup)}: Received an unknown screen {screen?.GetType().Name ?? "'null screen'"}. Retarding load state to 'unloaded'.");
                        SetRunState(RunState.Unloaded);
                        break;
                }
            }, delay: 0f); // min is one tick delay.
        }
    }
}
