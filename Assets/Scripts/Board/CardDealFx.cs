using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// Animación de "repartir": la carta sale de su mazo boca abajo, viaja a su espacio y al llegar se da vuelta revelando su cara.
/// La usan los espacios de monstruos (MonsterSlot) y de la tienda (TreasureSlot).
/// </summary>
public static class CardDealFx
{
    public const float TravelTime = 0.45f;
    public const float FlipHalf = 0.13f;

    /// <summary>Posición del mazo de Monstruos o de Tesoros en el tablero (null si no se encuentra).</summary>
    public static Vector3? DeckWorldPosition(DeckType deck)
    {
        if (deck == DeckType.Monster)
        {
            var m = Object.FindAnyObjectByType<MonsterDeckUI>();
            if (m != null) return m.deckRenderer != null ? m.deckRenderer.transform.position : m.transform.position;
        }
        else if (deck == DeckType.Treasure)
        {
            var t = Object.FindAnyObjectByType<TreasureDeckUI>();
            if (t != null) return t.transform.position;
        }
        else if (deck == DeckType.Room)
        {
            var r = GameObject.Find("MazoSalas"); // Gus: sale del mazo de habitaciones
            if (r != null) { var rsr = r.GetComponent<SpriteRenderer>(); return rsr != null ? rsr.bounds.center : r.transform.position; }
        }
        return null;
    }

    public static Sprite BackSprite(DeckType deck) =>
        Resources.Load<Sprite>(deck == DeckType.Monster ? "Cards/Back/Monster_Back" : deck == DeckType.Treasure ? "Cards/Back/Treasure_Back"
            : deck == DeckType.Room ? "Cards/Back/Room_Back" : "Cards/Back/Loot_Back");

    /// <summary>
    /// Inversa de Deal: una copia de la carta (boca arriba) en 'center' se da vuelta, queda boca abajo y viaja de vuelta al mazo.
    /// No toca la carta real (quien llama la quita de su espacio).
    /// </summary>
    public static void Undeal(Vector3 center, float height, Quaternion rot, Sprite front, int sortingLayerID, int sortingOrder, DeckType deck, System.Action onDone = null)
    {
        var to = DeckWorldPosition(deck);
        Sprite back = BackSprite(deck);
        if (!to.HasValue || back == null || front == null || height <= 0.0001f) { onDone?.Invoke(); return; }
        AudioManager.Play(GameAudioHooks.SfxToDeck, 0.9f, 0.05f, 0.08f); // vuelve al mazo
        var fly = new GameObject("CardUndealFlight");
        var fsr = fly.AddComponent<SpriteRenderer>();
        fsr.sprite = front;
        fsr.sortingLayerID = sortingLayerID;
        fsr.sortingOrder = sortingOrder + 300;
        float sFront = height / Mathf.Max(0.0001f, front.bounds.size.y);
        float sBack = height / Mathf.Max(0.0001f, back.bounds.size.y);
        fly.transform.position = center;
        fly.transform.rotation = rot;
        fly.transform.localScale = new Vector3(sFront, sFront, 1f);
        Vector3 end = to.Value; end.z = center.z;
        bool done = false;
        void Finish() { if (done) return; done = true; if (fly != null) Object.Destroy(fly); onDone?.Invoke(); }
        var seq = DOTween.Sequence().SetLink(fly);
        seq.Append(fly.transform.DOScaleX(0f, FlipHalf).SetEase(Ease.InQuad));
        seq.AppendCallback(() => { if (fsr != null) fsr.sprite = back; if (fly != null) fly.transform.localScale = new Vector3(0f, sBack, 1f); });
        seq.Append(fly.transform.DOScaleX(sBack, FlipHalf).SetEase(Ease.OutQuad));
        seq.Append(fly.transform.DOMove(end, TravelTime).SetEase(Ease.InCubic));
        seq.Join(fly.transform.DORotateQuaternion(rot * Quaternion.Euler(0f, 0f, 8f), TravelTime).SetEase(Ease.InCubic));
        seq.OnComplete(Finish);
        seq.OnKill(Finish);
    }

    public const float UndealTime = TravelTime + 2f * FlipHalf;

    /// <summary>
    /// Boss Rush!: una copia de la carta aparece boca abajo sobre el mazo y se da vuelta ahí mismo (queda boca arriba encima del mazo).
    /// Devuelve el objeto para quitarlo después (null si no se encuentra el mazo).
    /// </summary>
    public static GameObject RevealOnDeck(DeckType deck, Sprite front)
    {
        if (deck != DeckType.Monster || front == null) return null;
        var m = Object.FindAnyObjectByType<MonsterDeckUI>();
        var dr = m != null ? m.deckRenderer : null;
        if (dr == null) return null;
        Sprite back = BackSprite(deck);
        float height = dr.bounds.size.y;
        if (height <= 0.0001f) return null;
        var go = new GameObject("MonsterDeckReveal");
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sortingLayerID = dr.sortingLayerID;
        sr.sortingOrder = dr.sortingOrder + 60;
        go.transform.position = dr.bounds.center;
        go.transform.rotation = dr.transform.rotation;
        float sFront = height / Mathf.Max(0.0001f, front.bounds.size.y);
        if (back == null) { sr.sprite = front; go.transform.localScale = new Vector3(sFront, sFront, 1f); return go; }
        float sBack = height / Mathf.Max(0.0001f, back.bounds.size.y);
        sr.sprite = back;
        go.transform.localScale = new Vector3(sBack, sBack, 1f);
        var seq = DOTween.Sequence().SetLink(go);
        seq.Append(go.transform.DOScaleX(0f, FlipHalf).SetEase(Ease.InQuad));
        seq.AppendCallback(() => { if (sr != null) sr.sprite = front; if (go != null) go.transform.localScale = new Vector3(0f, sFront, 1f); });
        seq.Append(go.transform.DOScaleX(sFront, FlipHalf).SetEase(Ease.OutQuad));
        seq.Append(go.transform.DOPunchScale(new Vector3(sFront, sFront, 0f) * 0.08f, 0.2f, 8, 0.9f));
        return go;
    }

    /// <summary>
    /// 'card' ya está colocado en su posición/escala final con su cara puesta. Se oculta, y una copia boca abajo (dorso del mazo
    /// 'deck') viaja desde el mazo hasta ahí; al llegar se da vuelta y en la mitad del giro aparece la carta real, que termina el giro.
    /// La carta real nunca se mueve ni cambia de sprite (así no se rompe su tamaño, su collider ni lo que otros scripts le hagan).
    /// 'onDone' se llama al terminar (o si algo la corta).
    /// </summary>
    public static void Deal(Transform card, SpriteRenderer main, DeckType deck, System.Action onDone = null)
    {
        if (card == null || main == null || main.sprite == null) { onDone?.Invoke(); return; }
        var from = DeckWorldPosition(deck);
        Sprite back = BackSprite(deck);
        if (!from.HasValue || back == null) { onDone?.Invoke(); return; }

        // Tamaño real de la carta en el mundo (antes de ocultarla)
        float targetH = main.bounds.size.y;
        if (targetH <= 0.0001f) { onDone?.Invoke(); return; }

        // Ocultar la carta real (cara, estadísticas, textos) mientras viaja la copia boca abajo
        var hidden = new List<Renderer>();
        foreach (var r in card.GetComponentsInChildren<Renderer>(false))
            if (r != null && r.enabled) { r.enabled = false; hidden.Add(r); }

        var fly = new GameObject("CardDealFlight");
        var fsr = fly.AddComponent<SpriteRenderer>();
        fsr.sprite = back;
        fsr.sortingLayerID = main.sortingLayerID;
        fsr.sortingOrder = main.sortingOrder + 300;
        float s = targetH / Mathf.Max(0.0001f, back.bounds.size.y);
        Vector3 flyScale = new Vector3(s, s, 1f);
        Vector3 end = main.bounds.center; end.z = card.position.z;
        Vector3 start = from.Value; start.z = end.z;
        fly.transform.position = start;
        fly.transform.localScale = flyScale;
        fly.transform.rotation = card.rotation * Quaternion.Euler(0f, 0f, 8f);

        Vector3 realScale = card.localScale; // se vuelve a leer al revelar: mientras viaja, su espacio puede reajustar su tamaño (tienda)
        bool revealed = false, finished = false;
        void Reveal()
        {
            if (revealed) return;
            revealed = true;
            foreach (var r in hidden) if (r != null) r.enabled = true;
            if (fly != null) Object.Destroy(fly);
        }
        void Finish()
        {
            if (finished) return;
            finished = true;
            Reveal();
            if (card != null) card.localScale = realScale;
            onDone?.Invoke();
        }

        var seq = DOTween.Sequence().SetLink(fly);
        seq.Append(fly.transform.DOMove(end, TravelTime).SetEase(Ease.OutCubic));
        seq.Join(fly.transform.DORotateQuaternion(card.rotation, TravelTime).SetEase(Ease.OutCubic));
        seq.Append(fly.transform.DOScaleX(0f, FlipHalf).SetEase(Ease.InQuad));
        seq.AppendCallback(() =>
        {
            Reveal();
            if (card != null)
            {
                realScale = card.localScale;
                card.localScale = new Vector3(0f, realScale.y, realScale.z);
                card.DOScaleX(realScale.x, FlipHalf).SetEase(Ease.OutQuad).SetLink(card.gameObject).OnKill(Finish);
            }
            else Finish();
        });
        seq.OnKill(() => { if (!revealed) Finish(); });
    }
}
