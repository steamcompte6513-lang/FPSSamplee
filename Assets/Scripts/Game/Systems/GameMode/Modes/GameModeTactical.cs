using System;
using Unity.Entities;
using UnityEngine;

// Round based tactical mode inspired by Valorant/Cs style gameplay.
// Teams only have one life per round and fight to eliminate the other team.
public class GameModeTactical : IGameMode
{
    static readonly int s_AttackTeam = 0;
    static readonly int s_DefendTeam = 1;

    [ConfigVar(Name = "game.tactical.minplayers", DefaultValue = "2", Description = "Minimum players before match starts")]
    public static ConfigVar minPlayers;
    [ConfigVar(Name = "game.tactical.buytime", DefaultValue = "12", Description = "Round preparation time (seconds)")]
    public static ConfigVar buyTime;
    [ConfigVar(Name = "game.tactical.roundlength", DefaultValue = "95", Description = "Active round time (seconds)")]
    public static ConfigVar roundLength;
    [ConfigVar(Name = "game.tactical.postroundtime", DefaultValue = "6", Description = "Delay between rounds (seconds)")]
    public static ConfigVar postRoundTime;
    [ConfigVar(Name = "game.tactical.roundstowin", DefaultValue = "7", Description = "Rounds required to win the match")]
    public static ConfigVar roundsToWin;

    enum Phase
    {
        WaitingForPlayers,
        Buy,
        Active,
        RoundEnd,
        MatchEnd,
    }

    public void Initialize(GameWorld world, GameModeSystemServer gameModeSystemServer)
    {
        m_World = world;
        m_GameModeSystemServer = gameModeSystemServer;
        m_PlayersGroup = m_GameModeSystemServer.GetComponentGroup(typeof(PlayerState));

        m_GameModeSystemServer.CreateTeam("Attackers");
        m_GameModeSystemServer.CreateTeam("Defenders");

        Console.Write("Tactical game mode initialized");
    }

    public void Shutdown()
    {
    }

    public void Restart()
    {
        foreach (var team in m_GameModeSystemServer.teams)
            team.score = 0;

        m_RoundIndex = 0;
        m_Phase = Phase.WaitingForPlayers;
        m_GameModeSystemServer.SetRespawnEnabled(true);
        m_GameModeSystemServer.StartGameTimer(buyTime, "Waiting");
        UpdateReplicatedScore();
    }

    public void Update()
    {
        var players = m_PlayersGroup.GetComponentArray<PlayerState>();

        switch (m_Phase)
        {
            case Phase.WaitingForPlayers:
                if (players.Length < minPlayers.IntValue)
                {
                    if (m_GameModeSystemServer.GetGameTimer() == 0)
                        m_GameModeSystemServer.StartGameTimer(buyTime, "Waiting");
                    break;
                }

                StartRound();
                break;

            case Phase.Buy:
                UpdatePlayerGoals(players, "Préparation: placez-vous et changez d'agent");
                if (m_GameModeSystemServer.GetGameTimer() == 0)
                {
                    m_Phase = Phase.Active;
                    m_GameModeSystemServer.SetRespawnEnabled(false);
                    m_GameModeSystemServer.StartGameTimer(roundLength, "Round");
                    m_GameModeSystemServer.chatSystem.SendChatAnnouncement("Round live! Eliminez l'autre équipe.");
                }
                break;

            case Phase.Active:
                UpdatePlayerGoals(players, "Eliminez l'équipe adverse");
                var attackersAlive = 0;
                var defendersAlive = 0;
                CountAlivePlayers(players, ref attackersAlive, ref defendersAlive);

                if (attackersAlive == 0 || defendersAlive == 0 || m_GameModeSystemServer.GetGameTimer() == 0)
                {
                    var winner = s_DefendTeam;
                    if (defendersAlive == 0)
                        winner = s_AttackTeam;
                    else if (attackersAlive == 0)
                        winner = s_DefendTeam;
                    else if (m_GameModeSystemServer.GetGameTimer() == 0)
                        winner = s_DefendTeam;

                    EndRound(players, winner, attackersAlive, defendersAlive);
                }
                break;

            case Phase.RoundEnd:
                if (m_GameModeSystemServer.GetGameTimer() == 0)
                {
                    if (HasMatchWinner())
                        StartMatchEnd(players);
                    else
                        StartRound();
                }
                break;

            case Phase.MatchEnd:
                if (m_GameModeSystemServer.GetGameTimer() == 0)
                {
                    for (int i = 0; i < players.Length; i++)
                        players[i].displayGameResult = false;

                    m_GameModeSystemServer.Restart();
                }
                break;
        }

        UpdateReplicatedScore();
    }

    public void OnPlayerJoin(PlayerState player)
    {
        player.score = 0;
        m_GameModeSystemServer.AssignTeam(player);
    }

    public void OnPlayerRespawn(PlayerState player, ref Vector3 position, ref Quaternion rotation)
    {
        m_GameModeSystemServer.GetRandomSpawnTransform(player.teamIndex, ref position, ref rotation);
    }

    public void OnPlayerKilled(PlayerState victim, PlayerState killer)
    {
        if (killer != null && killer.teamIndex != victim.teamIndex)
            killer.score++;
    }

    void StartRound()
    {
        m_RoundIndex++;
        CleanupLivingCharacters();
        m_Phase = Phase.Buy;
        m_GameModeSystemServer.SetRespawnEnabled(true);
        m_GameModeSystemServer.StartGameTimer(buyTime, "Buy");
        m_GameModeSystemServer.chatSystem.SendChatAnnouncement($"Round {m_RoundIndex}: phase de préparation");
    }

    void EndRound(ComponentArray<PlayerState> players, int winner, int attackersAlive, int defendersAlive)
    {
        m_GameModeSystemServer.teams[winner].score++;
        m_Phase = Phase.RoundEnd;
        m_GameModeSystemServer.StartGameTimer(postRoundTime, "Round end");

        var message = $"Manche {m_RoundIndex} gagnée par {m_GameModeSystemServer.teams[winner].name} ({attackersAlive}v{defendersAlive})";
        m_GameModeSystemServer.chatSystem.SendChatAnnouncement(message);

        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            player.displayGoal = false;
            player.enableCharacterSwitch = true;
        }
    }

    void StartMatchEnd(ComponentArray<PlayerState> players)
    {
        m_Phase = Phase.MatchEnd;
        m_GameModeSystemServer.SetRespawnEnabled(false);
        m_GameModeSystemServer.StartGameTimer(postRoundTime, "PostMatch");

        var winner = m_GameModeSystemServer.teams[s_AttackTeam].score >= roundsToWin.IntValue ? s_AttackTeam : s_DefendTeam;
        m_GameModeSystemServer.chatSystem.SendChatAnnouncement($"Match terminé! {m_GameModeSystemServer.teams[winner].name} gagne.");

        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            player.displayGameResult = true;
            player.gameResult = player.teamIndex == winner ? "VICTORY" : "DEFEAT";
            player.displayGoal = false;
        }

        CleanupLivingCharacters();
    }

    void UpdatePlayerGoals(ComponentArray<PlayerState> players, string goalText)
    {
        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            player.displayGoal = true;
            player.goalString = goalText;
            player.goalCompletion = -1.0f;
            player.enableCharacterSwitch = m_Phase == Phase.Buy;
        }
    }

    void CountAlivePlayers(ComponentArray<PlayerState> players, ref int attackersAlive, ref int defendersAlive)
    {
        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            if (player.controlledEntity == Entity.Null)
                continue;

            var healthState = m_World.GetEntityManager().GetComponentData<HealthStateData>(player.controlledEntity);
            if (healthState.health <= 0)
                continue;

            if (player.teamIndex == s_AttackTeam)
                attackersAlive++;
            else if (player.teamIndex == s_DefendTeam)
                defendersAlive++;
        }
    }

    void CleanupLivingCharacters()
    {
        var players = m_PlayersGroup.GetComponentArray<PlayerState>();
        for (int i = 0; i < players.Length; i++)
        {
            var player = players[i];
            if (player.controlledEntity == Entity.Null)
                continue;

            if (m_World.GetEntityManager().HasComponent<Character>(player.controlledEntity))
                CharacterDespawnRequest.Create(m_GameModeSystemServer.PostUpdateCommands, player.controlledEntity);

            player.controlledEntity = Entity.Null;
        }
    }

    bool HasMatchWinner()
    {
        return m_GameModeSystemServer.teams[s_AttackTeam].score >= roundsToWin.IntValue ||
               m_GameModeSystemServer.teams[s_DefendTeam].score >= roundsToWin.IntValue;
    }

    void UpdateReplicatedScore()
    {
        m_GameModeSystemServer.gameModeState.teamScore0 = m_GameModeSystemServer.teams[s_AttackTeam].score;
        m_GameModeSystemServer.gameModeState.teamScore1 = m_GameModeSystemServer.teams[s_DefendTeam].score;
    }

    Phase m_Phase;
    int m_RoundIndex;
    ComponentGroup m_PlayersGroup;
    GameWorld m_World;
    GameModeSystemServer m_GameModeSystemServer;
}
