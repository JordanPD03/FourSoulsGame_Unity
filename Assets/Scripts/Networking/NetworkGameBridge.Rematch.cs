using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Fin de partida en red: "Jugar otra vez" es una votación (cuando votan todos, empieza una partida nueva con todo al
/// azar otra vez); "Volver al menú" de cualquiera manda a TODOS al menú. Si alguien se desconecta en la pantalla final,
/// también vuelven todos al menú.
/// </summary>
public partial class NetworkGameBridge
{
    private readonly HashSet<ulong> _rematchVotes = new HashSet<ulong>();
    private bool _sessionEnding;

    // ---------------- Entrada desde la pantalla de victoria ----------------

    public static void RequestRematchVote()
    {
        var b = Instance;
        if (b == null || !b.IsSpawned) { NetworkBootstrap.LeaveGame(true); return; } // sin red: reinicia directo
        if (b.IsServer) b.Server_AddRematchVote(b.NetworkManager.LocalClientId);
        else b.VoteRematchServerRpc();
    }

    public static void RequestReturnToMenu()
    {
        var b = Instance;
        if (b == null || !b.IsSpawned) { NetworkBootstrap.LeaveGame(false); return; }
        if (b.IsServer) b.Server_ReturnAllToMenu();
        else b.ReturnToMenuServerRpc();
    }

    // ---------------- Servidor ----------------

    [ServerRpc(RequireOwnership = false)]
    private void VoteRematchServerRpc(ServerRpcParams rpcParams = default)
    {
        Server_AddRematchVote(rpcParams.Receive.SenderClientId);
    }

    [ServerRpc(RequireOwnership = false)]
    private void ReturnToMenuServerRpc(ServerRpcParams rpcParams = default)
    {
        Server_ReturnAllToMenu();
    }

    private void Server_AddRematchVote(ulong clientId)
    {
        if (_sessionEnding) return;
        var gm = GameManager.Instance;
        if (gm == null || !gm.IsGameOver) return;
        _rematchVotes.Add(clientId);
        int total = NetworkManager.ConnectedClientsIds.Count;
        int count = 0;
        foreach (var id in NetworkManager.ConnectedClientsIds) if (_rematchVotes.Contains(id)) count++;
        RematchVotesClientRpc(count, total);
        if (count >= total) Server_StartRematch();
    }

    private void Server_StartRematch()
    {
        if (_sessionEnding) return;
        _sessionEnding = true;
        RematchStartClientRpc();
        StartCoroutine(HostLeaveAfterDelay(true));
    }

    private void Server_ReturnAllToMenu()
    {
        if (_sessionEnding) return;
        _sessionEnding = true;
        ReturnToMenuClientRpc();
        StartCoroutine(HostLeaveAfterDelay(false));
    }

    /// <summary>El host espera un instante (para que el aviso llegue a todos) antes de cerrar la sala.</summary>
    private IEnumerator HostLeaveAfterDelay(bool playAgain)
    {
        yield return new WaitForSecondsRealtime(0.5f);
        NetworkBootstrap.LeaveGame(playAgain);
    }

    /// <summary>Alguien se fue (cerró el juego) en la pantalla final: todos al menú.</summary>
    private void Server_HandleClientDisconnectedRematch(ulong clientId)
    {
        if (!IsServer || _sessionEnding || clientId == NetworkManager.ServerClientId) return;
        var gm = GameManager.Instance;
        if (gm == null || !gm.IsGameOver) return;
        Server_ReturnAllToMenu();
    }

    // ---------------- Clientes ----------------

    [ClientRpc]
    private void RematchVotesClientRpc(int count, int total)
    {
        VictoryUI.SetRematchVotes(count, total);
    }

    [ClientRpc]
    private void RematchStartClientRpc()
    {
        if (IsServer) return; // el host lo maneja en Server_StartRematch
        NetworkBootstrap.RejoinForRematch();
    }

    [ClientRpc]
    private void ReturnToMenuClientRpc()
    {
        if (IsServer) return;
        var gm = GameManager.Instance;
        if (gm != null && !gm.IsGameOver && PauseMenuUI.Instance != null) NetworkBootstrap.LeaveGameWithNotice("El host salió de la partida.");
        else NetworkBootstrap.LeaveGame(false);
    }
}
