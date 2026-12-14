using System.Collections.Generic;
using System.Linq;
using LobbyClient;
using PlasmaShared;
using ZeroKWeb;
using ZkData;

namespace ZkLobbyServer
{
    public class PlanetWarsServerBattle: AutoClosedServerBatle
    {
        private PlanetWarsMatchMaker.AttackOption prototype;

        public PlanetWarsServerBattle(ZkLobbyServer server, PlanetWarsMatchMaker.AttackOption option): base(server, null)
        {
            IsMatchMakerBattle = true;
            ApplicableRating = RatingCategory.Planetwars;
            EngineVersion = server.Engine;
            ModName = server.Game;
            FounderName = "PlanetWars #" + BattleID;
            Title = "PlanetWars " + BattleID;
            Mode = AutohostMode.Planetwars;
            MapName = option.Map;
            MaxPlayers = option.TeamSize*2;
            prototype = option;

            foreach (var pe in option.Attackers) Users[pe] = new UserBattleStatus(pe, server.ConnectedUsers.Get(pe)?.User, GenerateClientScriptPassword(pe)) {AllyNumber = 0};
            foreach (var pe in option.Defenders) Users[pe] = new UserBattleStatus(pe, server.ConnectedUsers.Get(pe)?.User, GenerateClientScriptPassword(pe)) { AllyNumber = 1 };

            // Committed attackers keep their slots even if they disconnect during defense.
            var offline = Users.Values.Where(x => x.LobbyUser == null).Select(x => x.Name).ToList();
            if (offline.Count > 0)
            {
                using (var db = new ZkDataContext())
                {
                    var ids = db.Accounts.Where(x => offline.Contains(x.Name)).Select(x => new { x.Name, x.AccountID })
                        .ToDictionary(x => x.Name, x => x.AccountID);
                    foreach (var name in offline) Users[name].LobbyUser = new User { Name = name, AccountID = ids[name] };
                }
            }

            if (ModOptions == null) ModOptions = new Dictionary<string, string>();

            SetCompetitiveModoptions();

            ValidateAndFillDetails();
        }

        public override void ValidateBattleStatus(UserBattleStatus ubs)
        {
            if (prototype.Attackers.Any(y => y == ubs.Name))
            {
                ubs.IsSpectator = false;
                ubs.AllyNumber = 0;
            } 
            else if (prototype.Defenders.Any(y => y == ubs.Name))
            {
                ubs.IsSpectator = false;
                ubs.AllyNumber = 1;
            }
            else
            {
                ubs.IsSpectator = true;
            }
        }
    }
}
