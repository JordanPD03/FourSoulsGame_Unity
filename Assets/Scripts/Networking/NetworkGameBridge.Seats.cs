using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Nombres de los jugadores (cada uno lo escribe en el menú) y orden de turnos al empezar una partida nueva:
/// después de elegir personaje, cada jugador tira un dado (los empatados vuelven a tirar), se ordenan de izquierda a
/// derecha y cada asiento pasa a ser su puesto en el orden (índice 0 = primer turno). Ver TurnOrderIntroUI.
/// </summary>
public partial class NetworkGameBridge
{
    private readonly Dictionary<ulong, string> _nameByClient = new Dictionary<ulong, string>();
    private const char NameSep = '\n';

    public static string CleanName(string name)
    {
        name = (name ?? "").Replace("\n", " ").Replace("\r", " ").Replace("|", "").Replace(";", "").Trim();
        if (name.Length > NetworkBootstrap.MaxNameLength) name = name.Substring(0, NetworkBootstrap.MaxNameLength).Trim();
        return name;
    }

    [ServerRpc(RequireOwnership = false)]
    private void RegisterNameServerRpc(string playerName, ServerRpcParams rpcParams = default)
    {
        Server_RegisterName(rpcParams.Receive.SenderClientId, playerName);
    }

    private void Server_RegisterName(ulong clientId, string playerName)
    {
        if (!IsServer) return;
        playerName = CleanName(playerName);
        if (string.IsNullOrEmpty(playerName)) return;
        _nameByClient[clientId] = playerName;
        if (_loadSnap == null && !_gameRunning) Server_BroadcastNames(); // en un guardado se usan los nombres guardados
    }

    /// <summary>Nombre de cada asiento (vacío = sin nombre todavía) a todos.</summary>
    private void Server_BroadcastNames()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        int n = gm.GetAllPlayers().Count;
        var names = new string[n];
        for (int i = 0; i < n; i++) names[i] = "";
        foreach (var kv in clientIdToPlayerIndex)
            if (kv.Value >= 0 && kv.Value < n && _nameByClient.TryGetValue(kv.Key, out var nm)) names[kv.Value] = nm;
        PlayerNamesClientRpc(string.Join(NameSep.ToString(), names));
    }

    [ClientRpc]
    private void PlayerNamesClientRpc(string joined) { ApplyNames(joined); }

    private static void ApplyNames(string joined)
    {
        var gm = GameManager.Instance;
        if (gm == null || joined == null) return;
        var names = joined.Split(NameSep);
        var players = gm.GetAllPlayers();
        for (int i = 0; i < names.Length && i < players.Count; i++)
            if (players[i] != null && !string.IsNullOrEmpty(names[i])) players[i].playerName = names[i];
    }

    // ============================================================ Orden de turnos

    /// <summary>
    /// Servidor: tiradas de dado para el orden de turnos, animación en todos y reasignación de asientos (el primero en
    /// tirar más alto queda como jugador 0). 'choices' (personaje por asiento) se reordena aquí mismo.
    /// </summary>
    private IEnumerator Server_TurnOrderIntro(List<CharacterType> choices)
    {
        var gm = GameManager.Instance;
        int n = choices.Count;
        if (gm == null || n < 2) yield break;

        // Tiradas: todos tiran; los que empatan con alguien vuelven a tirar (hasta 4 rondas; después, al azar)
        var keys = new List<int>[n];
        for (int i = 0; i < n; i++) keys[i] = new List<int>();
        var rounds = new List<int[]>();
        var rolling = Enumerable.Range(0, n).ToList();
        while (rolling.Count > 0 && rounds.Count < 4)
        {
            var round = new int[n];
            foreach (var i in rolling) { round[i] = Random.Range(1, 7); keys[i].Add(round[i]); }
            rounds.Add(round);
            var tied = new List<int>();
            foreach (var i in rolling)
                if (rolling.Any(j => j != i && keys[j].SequenceEqual(keys[i]))) tied.Add(i);
            rolling = tied;
        }
        foreach (var i in rolling) keys[i].Add(Random.Range(0, 1000)); // empate eterno: desempate invisible

        int Compare(int a, int b)
        {
            for (int k = 0; k < Mathf.Max(keys[a].Count, keys[b].Count); k++)
            {
                int va = k < keys[a].Count ? keys[a][k] : 0, vb = k < keys[b].Count ? keys[b][k] : 0;
                if (va != vb) return vb.CompareTo(va); // más alto primero
            }
            return a.CompareTo(b);
        }
        var order = Enumerable.Range(0, n).ToList();
        order.Sort(Compare);

        var names = Enumerable.Range(0, n).Select(i => gm.GetPlayer(i)?.playerName ?? $"Jugador {i + 1}").ToArray();
        var flat = rounds.SelectMany(r => r).ToArray();
        TurnOrderIntroClientRpc(string.Join(NameSep.ToString(), names), choices.Select(c => (int)c).ToArray(), rounds.Count, flat, order.ToArray());
        yield return new WaitForSecondsRealtime(TurnOrderIntroUI.SortDuration(rounds.Count));

        // Reasignar asientos: el k-ésimo en el orden pasa a ser el jugador k
        var newOf = new int[n];
        for (int k = 0; k < n; k++) newOf[order[k]] = k;
        var newChoices = order.Select(o => choices[o]).ToList();
        var newNames = order.Select(o => names[o]).ToArray();
        choices.Clear(); choices.AddRange(newChoices);

        var oldMachines = SeatMachines(); // PC de cada asiento con la numeración vieja (antes de reordenar)
        foreach (var cid in clientIdToPlayerIndex.Keys.ToList())
        {
            int old = clientIdToPlayerIndex[cid];
            if (old < 0 || old >= n) continue;
            clientIdToPlayerIndex[cid] = newOf[old];
        }
        {
            var sm = new string[Mathf.Max(n, _seatMachine.Length)];
            for (int i = 0; i < sm.Length; i++) sm[i] = i < n ? (order[i] < oldMachines.Length ? oldMachines[order[i]] : null) : _seatMachine[i];
            _seatMachine = sm;
        }
        foreach (var kv in clientIdToPlayerIndex)
        {
            if (kv.Key == NetworkManager.ServerClientId) { LocalPlayerIndex = kv.Value; ApplyLocalPerspective(kv.Value); continue; }
            AssignPlayerIndexClientRpc(kv.Value, n, new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { kv.Key } } });
        }
        SeatsReorderedClientRpc(string.Join(NameSep.ToString(), newNames), newChoices.Select(c => (int)c).ToArray());
        yield return new WaitForSecondsRealtime(TurnOrderIntroUI.PlaceDuration);
    }

    [ClientRpc]
    private void TurnOrderIntroClientRpc(string namesJoined, int[] characters, int roundCount, int[] rollsFlat, int[] order)
    {
        var names = (namesJoined ?? "").Split(NameSep);
        TurnOrderIntroUI.Play(names, characters, roundCount, rollsFlat, order);
    }

    /// <summary>Todos: los asientos ya están en orden de turno. Se aplican nombres y personajes, se arma el tablero y
    /// las cartas de la animación vuelan a su lugar.</summary>
    [ClientRpc]
    private void SeatsReorderedClientRpc(string namesJoined, int[] characters)
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        ApplyNames(namesJoined);
        gm.ApplyNetworkedCharacterSelections(characters.Select(c => (CharacterType)c).ToList());
        FindFirstObjectByType<BoardUIManager>()?.TrySetup();
        TurnOrderIntroUI.FlyToBoard();
        StartCoroutine(WaitMessageAfterPlacing());
    }

    /// <summary>Terminada la animación, si el reparto todavía no empezó (p. ej. Eden elige su objeto), vuelve el aviso de espera.</summary>
    private IEnumerator WaitMessageAfterPlacing()
    {
        yield return new WaitForSecondsRealtime(TurnOrderIntroUI.PlaceDuration);
        var gm = GameManager.Instance;
        System.Func<bool> started = () => IsServer ? (gm != null && gm.SetupIntroRunning) || _gameRunning : _setupBroadcastReceived;
        // El reparto del servidor sale justo al terminar SU animación: al cliente le llega un instante después. Se le da un margen
        // antes de mostrar "esperando a los demás" (antes aparecía ~1 s en los clientes aunque nadie estuviera eligiendo nada)
        float grace = 0f;
        while (!started() && grace < 2.5f) { grace += Time.unscaledDeltaTime; yield return null; }
        if (!started() && !CardDecisionPromptUI.IsOpen) _awaitingOtherPlayersCharacterChoice = true;
    }
}
