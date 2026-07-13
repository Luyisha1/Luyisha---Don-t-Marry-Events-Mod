using System;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ContentPatcher;

namespace SebastianStoodUpHelper
{
    public class ModEntry : Mod
    {
        public override void Entry(IModHelper helper)
        {
            helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
            helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        }

        private void OnGameLaunched(object sender, GameLaunchedEventArgs e)
        {
            var contentPatcher = this.Helper.ModRegistry.GetApi<IContentPatcherAPI>("Pathoschild.ContentPatcher");
            if (contentPatcher == null)
            {
                this.Monitor.Log("Content Patcher API not found.", LogLevel.Error);
                return;
            }

            contentPatcher.RegisterToken(this.ModManifest, "IsGone", () =>
            {
                if (Game1.player == null)
                    return new[] { "false" };

                int? leftDay = GetDepartureDay();
                if (leftDay.HasValue)
                {
                    int diff = (int)(Game1.stats.DaysPlayed - leftDay.Value);
                    if (diff < 112)
                    {
                        return new[] { "true" };
                    }
                }
                return new[] { "false" };
            });

            contentPatcher.RegisterToken(this.ModManifest, "HasReturned", () =>
            {
                if (Game1.player == null)
                    return new[] { "false" };

                int? leftDay = GetDepartureDay();
                if (leftDay.HasValue)
                {
                    int diff = (int)(Game1.stats.DaysPlayed - leftDay.Value);
                    if (diff >= 112 && diff < 224)
                    {
                        return new[] { "true" };
                    }
                }
                return new[] { "false" };
            });
        }

        private void OnDayStarted(object sender, DayStartedEventArgs e)
        {
            if (Game1.player == null)
                return;

            // 1. Process new rejection if the flag is present
            if (Game1.player.mailReceived.Contains("LuyishaSebastianRejected"))
            {
                Game1.player.mailReceived.Remove("LuyishaSebastianRejected");

                string dateFlag = "LuyishaSebastianRejectedDate_" + Game1.stats.DaysPlayed;
                if (!Game1.player.mailReceived.Contains(dateFlag))
                {
                    Game1.player.mailReceived.Add(dateFlag);
                }
                if (!Game1.player.mailReceived.Contains("LuyishaSebastianLeft"))
                {
                    Game1.player.mailReceived.Add("LuyishaSebastianLeft");
                }

                // Update friendship
                if (Game1.player.friendshipData.TryGetValue("Sebastian", out var friendship))
                {
                    friendship.Status = FriendshipStatus.Divorced;
                    friendship.Points = 0;
                }

                this.Monitor.Log($"[Sebastian Stood Up] Sebastian proposal rejected on day {Game1.stats.DaysPlayed}. Sebastian will leave Pelican Town.", LogLevel.Info);
                this.Helper.GameContent.InvalidateCache("Data/Characters");
                this.Helper.GameContent.InvalidateCache("Characters/Schedules/Sebastian");
            }

            // 2. Check if 2 years (224 days) have passed to reset his resentment
            int? leftDay = GetDepartureDay();
            if (leftDay.HasValue)
            {
                int diff = (int)(Game1.stats.DaysPlayed - leftDay.Value);
                if (diff >= 224)
                {
                    // Resentment expired: remove departure/left flags
                    string dateFlagPrefix = "LuyishaSebastianRejectedDate_";
                    var toRemove = Game1.player.mailReceived.Where(m => m.StartsWith(dateFlagPrefix) || m == "LuyishaSebastianLeft").ToList();
                    foreach (var flag in toRemove)
                    {
                        Game1.player.mailReceived.Remove(flag);
                    }

                    // Reset relationship
                    if (Game1.player.friendshipData.TryGetValue("Sebastian", out var friendship) && friendship.Status == FriendshipStatus.Divorced)
                    {
                        friendship.Status = FriendshipStatus.Friendly;
                        friendship.Points = 0;
                    }

                    this.Monitor.Log("[Sebastian Stood Up] 2 years have passed. Sebastian's departure period has ended, resetting relationship.", LogLevel.Info);
                    this.Helper.GameContent.InvalidateCache("Data/Characters");
                    this.Helper.GameContent.InvalidateCache("Characters/Schedules/Sebastian");
                    this.Helper.GameContent.InvalidateCache("Characters/Sebastian");
                    this.Helper.GameContent.InvalidateCache("Portraits/Sebastian");
                }
            }
        }

        private int? GetDepartureDay()
        {
            if (Game1.player == null)
                return null;

            foreach (string mail in Game1.player.mailReceived)
            {
                if (mail.StartsWith("LuyishaSebastianRejectedDate_"))
                {
                    string[] parts = mail.Split('_');
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int day))
                    {
                        return day;
                    }
                }
            }
            return null;
        }
    }
}
