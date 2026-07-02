using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using ContentPatcher;
using Netcode;
using HarmonyLib;

namespace TokenProvider
{
    /// <summary>
    /// SMAPI entry point that registers custom tokens for Content Patcher and implements exprometido translation and gift rejection.
    /// </summary>
    public class ModEntry : Mod
    {
        private bool wasEventRunning = false;
        private string runningEventId = null;
        private string fianceName = null;

        public static ITranslationHelper Translations;

        /// <summary>Called when the mod is loaded.</summary>
        /// <param name="helper">Provides simplified APIs for writing mods.</param>
        public override void Entry(IModHelper helper)
        {
            Translations = helper.Translation;
            helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
            helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            helper.Events.GameLoop.DayStarted += this.OnDayStarted;

            // Apply Harmony Patches
            var harmony = new Harmony(this.ModManifest.UniqueID);
            harmony.Patch(
                original: AccessTools.Method(typeof(NPC), nameof(NPC.tryToReceiveActiveObject)),
                prefix: new HarmonyMethod(typeof(TryToReceiveActiveObjectPatch), nameof(TryToReceiveActiveObjectPatch.Prefix))
            );

            helper.Events.Content.AssetRequested += this.OnAssetRequested;
        }

        /// <summary>Raised after the player loads a save slot.</summary>
        private void OnSaveLoaded(object sender, SaveLoadedEventArgs e)
        {
            // Migration: If the event already happened in a previous version of the mod,
            // the player won't have the PlantoA_ flags. We add them here automatically.
            if (Game1.player != null)
            {
                string[] candidates = new string[] { "Sebastian", "Alex" };
                bool isMarriedToRunaway = Game1.player.spouse == "Elliott" || Game1.player.spouse == "Abigail";

                if (isMarriedToRunaway)
                {
                    foreach (string name in candidates)
                    {
                        if (Game1.player.friendshipData.TryGetValue(name, out var friendship) && friendship.Status == FriendshipStatus.Divorced)
                        {
                            string flag = "PlantoA_" + name;
                            if (!Game1.player.mailReceived.Contains(flag))
                            {
                                Game1.player.mailReceived.Add(flag);
                                this.Monitor.Log($"[Luyisha Mod] Migration: Added ex-fiancé flag ({flag}) to correct the save file.", LogLevel.Info);
                            }
                        }
                    }
                }
            }

            this.Helper.GameContent.InvalidateCache("Strings/UI");
            this.Helper.GameContent.InvalidateCache("Strings/StringsFromCSFiles");
        }

        /// <summary>Raised at the start of each day.</summary>
        private void OnDayStarted(object sender, DayStartedEventArgs e)
        {
            // 1. Check if 2 years (224 days) have passed for any exprometido
            if (Game1.player != null)
            {
                List<string> expiredMails = new List<string>();
                foreach (string mail in Game1.player.mailReceived)
                {
                    if (mail.StartsWith("PlantoA_"))
                    {
                        string npcName = mail.Substring("PlantoA_".Length);
                        if (HasTwoYearsPassed(npcName))
                        {
                            expiredMails.Add(mail);
                            // Also find the date mail
                            string dateMailPrefix = "PlantoADate_" + npcName + "_";
                            foreach (string m in Game1.player.mailReceived)
                            {
                                if (m.StartsWith(dateMailPrefix))
                                    expiredMails.Add(m);
                            }
                            
                            // Reset relationship back to Friendly from Divorced
                            if (Game1.player.friendshipData.TryGetValue(npcName, out var friendship) && friendship.Status == FriendshipStatus.Divorced)
                            {
                                friendship.Status = FriendshipStatus.Friendly;
                                friendship.Points = 0;
                            }

                            this.Monitor.Log($"[Luyisha Mod] 2 years have passed since you stood up {npcName}. Their resentment has expired.", LogLevel.Info);
                        }
                    }
                }
                foreach (string mail in expiredMails)
                {
                    Game1.player.mailReceived.Remove(mail);
                }
            }

            // 2. Inject gossip dialogues on Day 1
            string activeTopic = null;
            if (Game1.player.activeDialogueEvents.ContainsKey("EscapeGossip_Elliott"))
                activeTopic = "EscapeGossip_Elliott";
            else if (Game1.player.activeDialogueEvents.ContainsKey("EscapeGossip_Abigail"))
                activeTopic = "EscapeGossip_Abigail";

            if (activeTopic != null)
            {
                int remainingDays = Game1.player.activeDialogueEvents[activeTopic];
                this.Monitor.Log($"[Luyisha Mod] Active gossip topic ({activeTopic}). Remaining days: {remainingDays}", LogLevel.Info);
                
                if (remainingDays == 2)
                {
                    this.Monitor.Log("[Luyisha Mod] It is Day 1 of the escape. Injecting gossip dialogues and wedding congratulations...", LogLevel.Info);
                    string marriageKey = "marriage_" + Game1.player.spouse;

                    foreach (var npc in Utility.getAllCharacters())
                    {
                        if (npc.Dialogue != null && npc.Dialogue.TryGetValue(activeTopic, out string gossipText))
                        {
                            npc.CurrentDialogue.Clear();

                            string marriageText = null;
                            string finalMarriageKey = null;

                            if (npc.Dialogue.TryGetValue(marriageKey, out string specificMarriageText))
                            {
                                marriageText = specificMarriageText;
                                finalMarriageKey = marriageKey;
                            }
                            else if (npc.Dialogue.TryGetValue("marriage", out string genericMarriageText))
                            {
                                marriageText = genericMarriageText;
                                finalMarriageKey = "marriage";
                            }

                            if (!string.IsNullOrEmpty(marriageText))
                            {
                                npc.CurrentDialogue.Push(new Dialogue(npc, finalMarriageKey, marriageText));
                            }

                            npc.CurrentDialogue.Push(new Dialogue(npc, activeTopic, gossipText));
                        }
                    }
                }
            }
        }

        /// <summary>Helper to check if 2 years (224 days) have passed since the event.</summary>
        private bool HasTwoYearsPassed(string npcName)
        {
            string prefix = "PlantoADate_" + npcName + "_";
            foreach (string mail in Game1.player.mailReceived)
            {
                if (mail.StartsWith(prefix))
                {
                    string daysStr = mail.Substring(prefix.Length);
                    if (int.TryParse(daysStr, out int stoodUpDay))
                    {
                        int currentDay = (int)Game1.stats.DaysPlayed;
                        if (currentDay - stoodUpDay >= 224)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>Event raised after the game is launched, right before the first update tick.</summary>
        private void OnGameLaunched(object sender, GameLaunchedEventArgs e)
        {
            var content = this.Helper.ModRegistry.GetApi<IContentPatcherAPI>("Pathoschild.ContentPatcher");
            if (content == null)
            {
                this.Monitor.Log("Content Patcher API no encontrado.", LogLevel.Error);
                return;
            }

            content.RegisterToken(this.ModManifest, "TopRomanceNPC", () => new[] { GetTopRomanceNPC() });
            content.RegisterToken(this.ModManifest, "IsNightBeforeWedding", () => new[] { IsNightBeforeWedding() ? "true" : "false" });
            content.RegisterToken(this.ModManifest, "ConditionElliott", () => new[] { GetConditionElliott() });
            content.RegisterToken(this.ModManifest, "ConditionAbigail", () => new[] { GetConditionAbigail() });
            content.RegisterToken(this.ModManifest, "ConditionSebastian", () => new[] { GetConditionSebastian() });
            content.RegisterToken(this.ModManifest, "ConditionShane", () => new[] { GetConditionShane() });
            content.RegisterToken(this.ModManifest, "ConditionHaley", () => new[] { GetConditionHaley() });
            content.RegisterToken(this.ModManifest, "ConditionLeah", () => new[] { GetConditionLeah() });
            content.RegisterToken(this.ModManifest, "FarmhouseUpgradeLevel", () => new[] { GetFarmhouseUpgradeLevel() });
            content.RegisterToken(this.ModManifest, "DaysSinceEscape", () => new[] { GetDaysSinceEscape() });
            content.RegisterToken(this.ModManifest, "StoodUpNPC", () => new[] { GetStoodUpNPC() });
        }



        /// <summary>Monitors the custom events and handles their completion.</summary>
        private void OnUpdateTicked(object sender, UpdateTickedEventArgs e)
        {
            if (!Context.IsWorldReady)
                return;

            if (Game1.CurrentEvent != null && (Game1.CurrentEvent.id == "99123451" || Game1.CurrentEvent.id == "99123461" || Game1.CurrentEvent.id == "99123471" || Game1.CurrentEvent.id == "99123481" || Game1.CurrentEvent.id == "99123491" || Game1.CurrentEvent.id == "99123501"))
            {
                wasEventRunning = true;
                runningEventId = Game1.CurrentEvent.id;

                if (fianceName == null)
                {
                    foreach (var kvp in Game1.player.friendshipData.Pairs)
                    {
                        if (kvp.Value.CountdownToWedding == 1)
                        {
                            fianceName = kvp.Key;
                            break;
                        }
                    }
                }
            }
            else if (wasEventRunning)
            {
                wasEventRunning = false;
                string eventId = runningEventId;
                string fiance = fianceName;

                runningEventId = null;
                fianceName = null;

                HandleEventEnded(eventId, fiance);
            }
        }

        /// <summary>Performs the marriage/breakup operations and advances to the next day.</summary>
        private void HandleEventEnded(string eventId, string fiance)
        {
            string newSpouse = "";
            if (eventId == "99123451") newSpouse = "Elliott";
            else if (eventId == "99123461") newSpouse = "Abigail";
            else if (eventId == "99123471") newSpouse = "Sebastian";
            else if (eventId == "99123481") newSpouse = "Shane";
            else if (eventId == "99123491") newSpouse = "Haley";
            else if (eventId == "99123501") newSpouse = "Leah";

            string runawayMail = "LuyishaRanAway_" + newSpouse;
            
            this.Monitor.Log($"[Luyisha Mod] Event finished: {eventId}. Fiancé detected via tick: {fiance}", LogLevel.Info);

            if (string.IsNullOrEmpty(fiance))
            {
                foreach (var kvp in Game1.player.friendshipData.Pairs)
                {
                    if (kvp.Value.CountdownToWedding > 0 || kvp.Value.Status == FriendshipStatus.Engaged)
                    {
                        fiance = kvp.Key;
                        this.Monitor.Log($"[Luyisha Mod] Fiancé detected via fallback: {fiance}", LogLevel.Info);
                        break;
                    }
                }
            }

            this.Monitor.Log($"[Luyisha Mod] Searching for escape flag: {runawayMail}", LogLevel.Info);

            bool ranAway = Game1.player.mailReceived.Contains(runawayMail);
            this.Monitor.Log($"[Luyisha Mod] Was escape chosen?: {ranAway}", LogLevel.Info);

            if (ranAway)
            {
                Game1.player.mailReceived.Remove(runawayMail);

                // Cancel the wedding with the fiancé if there is one
                if (!string.IsNullOrEmpty(fiance))
                {
                    if (Game1.player.friendshipData.TryGetValue(fiance, out var fianceFriendship))
                    {
                        var countdownField = this.Helper.Reflection.GetField<NetInt>(fianceFriendship, "countdownToWedding", false);
                        if (countdownField != null)
                        {
                            countdownField.GetValue().Value = 0;
                            this.Monitor.Log($"[Luyisha Mod] Wedding with {fiance} successfully cancelled.", LogLevel.Info);
                        }
                        fianceFriendship.Status = FriendshipStatus.Divorced;
                        fianceFriendship.Points = 0;
                    }
                    Game1.player.mailReceived.Add("PlantoA_" + fiance);
                    Game1.player.mailReceived.Add("PlantoADate_" + fiance + "_" + Game1.stats.DaysPlayed);
                    this.Monitor.Log($"[Luyisha Mod] Added PlantoA_{fiance} flag to the player.", LogLevel.Info);
                }

                // Marry the new NPC
                Game1.player.spouse = newSpouse;
                if (Game1.player.friendshipData.TryGetValue(newSpouse, out var spouseFriendship))
                {
                    spouseFriendship.Status = FriendshipStatus.Married;
                    spouseFriendship.Points = 3000;
                    this.Monitor.Log($"[Luyisha Mod] Marriage with {newSpouse} successfully established.", LogLevel.Info);
                }

                // Add conversation topic
                string topic = "EscapeGossip_" + newSpouse;
                
                int days = 7;
                try
                {
                    string cpConfigPath = System.IO.Path.Combine(this.Helper.DirectoryPath, "..", "[CP] Luyisha - Don't Marry Events", "config.json");
                    if (System.IO.File.Exists(cpConfigPath))
                    {
                        string json = System.IO.File.ReadAllText(cpConfigPath);
                        int keyIndex = json.IndexOf("\"GossipDays\":");
                        if (keyIndex != -1)
                        {
                            string sub = json.Substring(keyIndex + "\"GossipDays\":".Length).Trim();
                            string numStr = "";
                            foreach (char c in sub)
                            {
                                if (char.IsDigit(c))
                                {
                                    numStr += c;
                                }
                                else if (numStr.Length > 0)
                                {
                                    break;
                                }
                            }
                            if (int.TryParse(numStr, out int val))
                            {
                                days = val;
                                if (days < 1) days = 1;
                                if (days > 7) days = 7;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // Fallback to 7 days if error reading config
                }

                Game1.player.activeDialogueEvents[topic] = days;
            }

            // Check for option 3 or option 4 flags (to adjust friendship to absolute values)
            string optionThreeMail = "LuyishaOptionThree_" + newSpouse;
            string optionRejectMail = "LuyishaOptionReject_" + newSpouse;

            if (Game1.player.mailReceived.Contains(optionThreeMail))
            {
                Game1.player.mailReceived.Remove(optionThreeMail);
                if (Game1.player.friendshipData.TryGetValue(newSpouse, out var friendship))
                {
                    friendship.Points = 500; // 2 hearts
                    this.Monitor.Log($"[Luyisha Mod] Option 3 chosen. Set friendship with {newSpouse} to exactly 2 hearts (500 pts).", LogLevel.Info);
                }
            }
            else if (Game1.player.mailReceived.Contains(optionRejectMail))
            {
                Game1.player.mailReceived.Remove(optionRejectMail);
                if (Game1.player.friendshipData.TryGetValue(newSpouse, out var friendship))
                {
                    friendship.Points = 0; // 0 hearts
                    this.Monitor.Log($"[Luyisha Mod] Option 4 chosen. Set friendship with {newSpouse} to exactly 0 hearts (0 pts).", LogLevel.Info);
                }
            }

            // Transition to the next day
            Game1.globalFadeToBlack(() =>
            {
                Game1.newDayAfterFade(() =>
                {
                    Game1.player.forceCanMove();
                });
            }, 0.02f);
        }

        /// <summary>Returns the name of the fiancé if a wedding is tomorrow, otherwise the current spouse, or empty string.</summary>
        private string GetTopRomanceNPC()
        {
            if (Game1.player == null)
                return string.Empty;

            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                    return kvp.Key;
            }

            return Game1.player.spouse ?? string.Empty;
        }

        /// <summary>Determines whether it is night and a wedding is scheduled for tomorrow.</summary>
        private bool IsNightBeforeWedding()
        {
            if (Game1.player == null)
                return false;

            if (Game1.timeOfDay < 2000)
                return false;

            foreach (var friendship in Game1.player.friendshipData.Values)
            {
                if (friendship.CountdownToWedding == 1)
                    return true;
            }

            return false;
        }

        /// <summary>Returns the event precondition for Elliott's event.</summary>
        private string GetConditionElliott()
        {
            if (Game1.player == null)
                return "n LuyishaImpossibleFlag";

            string fiance = null;
            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                {
                    fiance = kvp.Key;
                    break;
                }
            }

            if (fiance != null && fiance != "Elliott")
            {
                if (Game1.player.friendshipData.TryGetValue("Elliott", out var friendship))
                {
                    if (friendship.IsDating() || friendship.Points >= 2000)
                    {
                        return "t 2000 2530";
                    }
                }
            }

            return "n LuyishaImpossibleFlag";
        }

        /// <summary>Returns the event precondition for Abigail's event.</summary>
        private string GetConditionAbigail()
        {
            if (Game1.player == null)
                return "n LuyishaImpossibleFlag";

            string fiance = null;
            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                {
                    fiance = kvp.Key;
                    break;
                }
            }

            if (fiance != null && fiance != "Abigail")
            {
                if (Game1.player.friendshipData.TryGetValue("Abigail", out var friendship))
                {
                    if (friendship.IsDating() || friendship.Points >= 2000)
                    {
                        return "t 2000 2530";
                    }
                }
            }

            return "n LuyishaImpossibleFlag";
        }

        /// <summary>Returns the event precondition for Sebastian's event.</summary>
        private string GetConditionSebastian()
        {
            if (Game1.player == null)
                return "n LuyishaImpossibleFlag";

            string fiance = null;
            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                {
                    fiance = kvp.Key;
                    break;
                }
            }

            if (fiance != null && fiance != "Sebastian")
            {
                if (Game1.player.friendshipData.TryGetValue("Sebastian", out var friendship))
                {
                    if (friendship.IsDating() || friendship.Points >= 2000)
                    {
                        return "t 2000 2530";
                    }
                }
            }

            return "n LuyishaImpossibleFlag";
        }

        /// <summary>Returns the event precondition for Shane's event.</summary>
        private string GetConditionShane()
        {
            if (Game1.player == null)
                return "n LuyishaImpossibleFlag";

            string fiance = null;
            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                {
                    fiance = kvp.Key;
                    break;
                }
            }

            if (fiance != null && fiance != "Shane")
            {
                if (Game1.player.friendshipData.TryGetValue("Shane", out var friendship))
                {
                    if (friendship.IsDating() || friendship.Points >= 2000)
                    {
                        return "t 2000 2530";
                    }
                }
            }

            return "n LuyishaImpossibleFlag";
        }

        /// <summary>Returns the event precondition for Haley's event.</summary>
        private string GetConditionHaley()
        {
            if (Game1.player == null)
                return "n LuyishaImpossibleFlag";

            string fiance = null;
            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                {
                    fiance = kvp.Key;
                    break;
                }
            }

            if (fiance != null && fiance != "Haley")
            {
                if (Game1.player.friendshipData.TryGetValue("Haley", out var friendship))
                {
                    if (friendship.IsDating() || friendship.Points >= 2000)
                    {
                        return "t 2000 2530";
                    }
                }
            }

            return "n LuyishaImpossibleFlag";
        }

        /// <summary>Returns the event precondition for Leah's event.</summary>
        private string GetConditionLeah()
        {
            if (Game1.player == null)
                return "n LuyishaImpossibleFlag";

            string fiance = null;
            foreach (var kvp in Game1.player.friendshipData.Pairs)
            {
                if (kvp.Value.CountdownToWedding == 1)
                {
                    fiance = kvp.Key;
                    break;
                }
            }

            if (fiance != null && fiance != "Leah")
            {
                if (Game1.player.friendshipData.TryGetValue("Leah", out var friendship))
                {
                    if (friendship.IsDating() || friendship.Points >= 2000)
                    {
                        return "t 2000 2530";
                    }
                }
            }

            return "n LuyishaImpossibleFlag";
        }

        /// <summary>Returns the actual upgrade level of the current farmhouse or cabin location.</summary>
        private string GetFarmhouseUpgradeLevel()
        {
            if (Game1.currentLocation is StardewValley.Locations.FarmHouse house)
            {
                return house.upgradeLevel.ToString();
            }
            return "1"; // Fallback to 1
        }

        /// <summary>Returns the number of days passed since the wedding escape took place.</summary>
        private string GetDaysSinceEscape()
        {
            if (Game1.player == null)
                return "none";

            foreach (string mail in Game1.player.mailReceived)
            {
                if (mail.StartsWith("PlantoADate_"))
                {
                    string[] parts = mail.Split('_');
                    if (parts.Length >= 3 && int.TryParse(parts[2], out int escapeDay))
                    {
                        int diff = (int)(Game1.stats.DaysPlayed - escapeDay);
                        return diff.ToString();
                    }
                }
            }

            return "none";
        }

        /// <summary>Returns the name of the NPC that was stood up at the altar.</summary>
        private string GetStoodUpNPC()
        {
            if (Game1.player == null)
                return string.Empty;

            foreach (string mail in Game1.player.mailReceived)
            {
                if (mail.StartsWith("PlantoA_"))
                {
                    return mail.Substring("PlantoA_".Length);
                }
            }

            return string.Empty;
        }

        /// <summary>Raised when an asset is being loaded from the game content.</summary>
        private void OnAssetRequested(object sender, AssetRequestedEventArgs e)
        {
            if (e.NameWithoutLocale.IsEquivalentTo("Strings/UI"))
            {
                e.Edit(asset =>
                {
                    var editor = asset.AsDictionary<string, string>();
                    if (Game1.player != null && Game1.player.mailReceived.Any(m => m.StartsWith("PlantoA_")))
                    {
                        editor.Data["SocialPage_Divorced_Male"] = Translations.Get("label.exprometido");
                        editor.Data["SocialPage_Divorced_Female"] = Translations.Get("label.exprometida");
                        this.Monitor.Log("[Luyisha Mod] Translated the relationship label in Strings/UI to Ex-fiancé/fiancée.", LogLevel.Info);
                    }
                });
            }
            else if (e.NameWithoutLocale.IsEquivalentTo("Strings/StringsFromCSFiles"))
            {
                e.Edit(asset =>
                {
                    var editor = asset.AsDictionary<string, string>();
                    if (Game1.player != null && Game1.player.mailReceived.Any(m => m.StartsWith("PlantoA_")))
                    {
                        editor.Data["NPC.cs.4457"] = Translations.Get("label.exprometida");
                        editor.Data["NPC.cs.4458"] = Translations.Get("label.exprometido");
                        this.Monitor.Log("[Luyisha Mod] Translated the relationship label in StringsFromCSFiles to Ex-fiancé/fiancée.", LogLevel.Info);
                    }
                });
            }
        }
    }

    // --- HARMONY PATCHES ---

    /// <summary>Patches the gift giving logic to block gifts to the stood-up NPC and show their GiftReject dialogue.</summary>
    public static class TryToReceiveActiveObjectPatch
    {
        public static bool Prefix(NPC __instance, Farmer who, bool probe, ref bool __result)
        {
            if (who != null && who.mailReceived.Contains("PlantoA_" + __instance.Name))
            {
                if (!probe)
                {
                    string dialogueText = ModEntry.Translations.Get("stoodup.gift_reject_fallback");
                    if (__instance.Dialogue != null && __instance.Dialogue.TryGetValue("GiftReject", out string customText))
                    {
                        dialogueText = customText;
                    }

                    __instance.CurrentDialogue.Clear();
                    __instance.CurrentDialogue.Push(new Dialogue(__instance, "GiftReject", dialogueText));
                    Game1.drawDialogue(__instance);
                }

                __result = false;
                return false; // Block gift giving
            }
            return true;
        }
    }
}
