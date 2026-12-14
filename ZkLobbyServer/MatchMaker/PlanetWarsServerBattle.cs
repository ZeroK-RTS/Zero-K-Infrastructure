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

            foreach (var pe in option.Attackers) Users[pe] = new UserBattleStatus(pe, GetUser(pe), GenerateClientScriptPassword(pe)) {AllyNumber = 0};
            foreach (var pe in option.Defenders) Users[pe] = new UserBattleStatus(pe, GetUser(pe), GenerateClientScriptPassword(pe)) { AllyNumber = 1 };

            if (ModOptions == null) ModOptions = new Dictionary<string, string>();

            SetCompetitiveModoptions();

            ValidateAndFillDetails();
        }

        // Attackers keep their slot if they disconnect during defense, so they can be offline here.
        private User GetUser(string name)
        {
            var user = server.ConnectedUsers.Get(name)?.User;
            if (user != null) return user;

            user = new User();
            using (var db = new ZkDataContext()) LoginChecker.UpdateUserFromAccount(user, Account.AccountByName(db, name));
            return user;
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
