using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Tilemaps;

[DisallowMultipleComponent, DefaultExecutionOrder(360)]
internal sealed class PlayerShoreSpray : MonoBehaviour, ILocalPlayerActorConsumer
{
    private const float Reach = 1.85f;
    private const float BelowPlayerArcMultiplier = 1.45f;
    private const float BelowPlayerSpawnYOffset = 0.8f;
    private const float JetpackSideOffset = .48f;
    private const float JetpackDownOffset = .12f;
    private const float MinSpeed = 1.4f;
    private const int Capacity = 48;

    private struct Droplet
    {
        public SpriteRenderer Renderer;
        public Vector2 Origin, Velocity;
        public float Age, Life, Size, Arc;
    }

    private readonly Droplet[] droplets = new Droplet[Capacity];
    private readonly System.Random random = new();
    private Tilemap waterMap, groundMap;
    private TileBase waterTile;
    private PlayerDirectionalColliders feet;
    private PlayerLocationState location;
    private PlayerInfo actor;
    private PlayerSpriteMotion body;
    private PlayerWeaponRig weapon;
    private MatchId match;
    private Sprite pixel;
    private Vector2 previous;
    private bool hasPrevious;
    private int nextDroplet;
    private float wait;

    internal void Configure(Tilemap water, Tilemap ground, TileBase flatWater)
    {
        waterMap = water;
        groundMap = ground;
        waterTile = flatWater;
    }

    public void PrepareLocalActor(MatchId matchId, PlayerId playerId) => ClearActor();

    public void BindLocalActor(MatchId matchId, PlayerId playerId, GameObject player)
    {
        ClearActor();
        if (!player) return;
        match = matchId;
        actor = player.GetComponent<PlayerInfo>();
        body = player.GetComponentInChildren<PlayerSpriteMotion>(true);
        weapon = player.GetComponentInChildren<PlayerWeaponRig>(true);
        feet = player.GetComponent<PlayerDirectionalColliders>();
        location = player.GetComponent<PlayerLocationState>();
    }

    public void UnbindLocalActor(MatchId matchId)
    {
        if (match == matchId) ClearActor();
    }

    private void LateUpdate()
    {
        if (!actor || actor.curHp <= 0 || (location && location.IsInSpaceship))
        {
            ResetSpray();
            return;
        }

        float dt = FieldSimulationTime.DeltaTime(actor);
        Vector2 point = feet ? (Vector2)feet.GroundPosition : (Vector2)actor.transform.position;
        Vector2 travel = point - previous;
        previous = point;
        if (!hasPrevious || dt <= 0f)
        {
            hasPrevious = true;
            return;
        }

        AdvanceDroplets(dt);
        wait -= dt;
        float distance = travel.magnitude;
        if (wait > 0f || distance > Mathf.Max(3f, dt * 70f) ||
            !waterMap || !waterMap.isActiveAndEnabled || !groundMap || !waterTile ||
            !waterMap.TryGetComponent<TilemapRenderer>(out var waterRenderer) || !waterRenderer.enabled)
            return;

        if (!TryFindWater(point, out Vector2 contact, out float proximity)) return;

        float jetpackSide = GetJetpackSide();
        Vector2 shore = contact - point;
        Vector2 outward = shore.normalized;
        bool sideShore = Mathf.Abs(shore.x) > Mathf.Abs(shore.y);
        if (sideShore && shore.x * jetpackSide <= 0f) return;
        if (!sideShore && jetpackSide != 0f)
            contact = OffsetBehindJetpack(contact, jetpackSide);

        if (!pixel) CreatePool(waterRenderer);
        float speed = distance / dt;
        float moving = Mathf.InverseLerp(MinSpeed, 5f, speed);
        Vector2 wake = distance > .001f ? -travel / distance : outward;
        int count = Mathf.RoundToInt(Mathf.Lerp(2f, Mathf.Lerp(10f, 5f, moving), proximity));
        for (int i = 0; i < count; i++) Emit(contact, outward, wake, proximity, moving);
        wait = Mathf.Lerp(.25f, Mathf.Lerp(.12f, .09f, moving), proximity);
    }

    private float GetJetpackSide()
    {
        if (body && body.UsesSpaceManBody)
            return body.SpaceManFacing == PlayerAimFacing.Right ? -1f : 1f;

        if (!weapon) return 0f;
        return -System.Math.Sign(PlayerAimUtility.GetFacingDirection(weapon.Facing).x);
    }

    private Vector2 OffsetBehindJetpack(Vector2 contact, float side)
    {
        Vector2 offset = new(side * JetpackSideOffset, -JetpackDownOffset);
        for (int i = 0; i < 3; i++)
        {
            Vector2 shifted = contact + offset;
            var cell = waterMap.WorldToCell(new Vector3(shifted.x, shifted.y, waterMap.transform.position.z));
            if (waterMap.GetTile(cell) == waterTile && !groundMap.HasTile(cell)) return shifted;
            offset *= .5f;
        }
        return contact;
    }

    private bool TryFindWater(Vector2 point, out Vector2 contact, out float proximity)
    {
        Vector3 pos = new(point.x, point.y, waterMap.transform.position.z);
        Vector3Int cell = waterMap.WorldToCell(pos);
        Vector3Int min = waterMap.WorldToCell(pos - new Vector3(Reach, Reach));
        Vector3Int max = waterMap.WorldToCell(pos + new Vector3(Reach, Reach));
        Vector3 origin = waterMap.CellToWorld(cell);
        float xInset = Vector3.Distance(origin, waterMap.CellToWorld(cell + Vector3Int.right)) * .36f;
        float yInset = Vector3.Distance(origin, waterMap.CellToWorld(cell + Vector3Int.up)) * .36f;
        float best = Reach * Reach;
        contact = default;
        Vector3Int groundCell = groundMap.WorldToCell(new Vector3(point.x, point.y, groundMap.transform.position.z));
        if (!groundMap.HasTile(groundCell))
        {
            proximity = 0f;
            return false;
        }

        for (int y = min.y; y <= max.y; y++)
        for (int x = min.x; x <= max.x; x++)
        {
            var candidate = new Vector3Int(x, y, cell.z);
            if (waterMap.GetTile(candidate) != waterTile || groundMap.HasTile(candidate)) continue;
            Vector2 center = waterMap.GetCellCenterWorld(candidate);
            float upperInset = point.y > center.y ? yInset * 1.28f : yInset;
            Vector2 closest = new(Mathf.Clamp(point.x, center.x - xInset, center.x + xInset),
                Mathf.Clamp(point.y, center.y - yInset, center.y + upperInset));
            float d = (point - closest).sqrMagnitude;
            if (d >= best) continue;
            contact = closest;
            best = d;
        }

        proximity = 1f - Mathf.Sqrt(best) / Reach;
        return best < Reach * Reach;
    }

    private void CreatePool(TilemapRenderer waterRenderer)
    {
        pixel = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f), 1f);
        pixel.hideFlags = HideFlags.DontSave;
        var parent = new GameObject("Player Shore Spray").transform;
        parent.SetParent(transform, false);
        var layer = groundMap.GetComponent<TilemapRenderer>();
        if (!layer) layer = waterRenderer;
        int order = layer.sortingOrder;
        if (layer.sortingLayerID == waterRenderer.sortingLayerID)
            order = Mathf.Max(order, waterRenderer.sortingOrder + 1);

        for (int i = 0; i < Capacity; i++)
        {
            var drop = new GameObject("Droplet", typeof(SpriteRenderer)).GetComponent<SpriteRenderer>();
            drop.transform.SetParent(parent, false);
            drop.sprite = pixel;
            drop.sortingLayerID = layer.sortingLayerID;
            drop.sortingOrder = order + 1;
            drop.enabled = false;
            droplets[i].Renderer = drop;
        }
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());

    private void Emit(Vector2 origin, Vector2 outward, Vector2 wake, float proximity, float moving)
    {
        ref var d = ref droplets[nextDroplet];
        nextDroplet = (nextDroplet + 1) % Capacity;

        // 제자리에서는 수면을 향해 부채꼴로 퍼지고, 이동할 때는 뒤로 길게 흐른다.
        float angle = Range(-68f, 68f);
        Vector2 fan = Quaternion.Euler(0f, 0f, angle) * (Vector3)outward;
        var side = new Vector2(-wake.y, wake.x);
        Vector2 drift = wake * Range(1.4f, 3.2f) + side * Range(-.48f, .48f);
        float belowPlayer = Mathf.Clamp01(-outward.y);
        d.Origin = origin + Vector2.up * BelowPlayerSpawnYOffset * belowPlayer;
        d.Velocity = Vector2.Lerp(fan * Range(.9f, 2.15f), drift, moving);
        if (d.Velocity.y < 0f) d.Velocity.y *= Mathf.Lerp(1f, .28f, belowPlayer);
        d.Age = 0f;
        d.Life = Range(.29f, .48f);
        d.Size = Range(.10f, .19f) * Mathf.Lerp(.73f, 1f, proximity);
        d.Arc = Range(.32f, .63f) * Mathf.Lerp(.42f, 1f, proximity) * Mathf.Lerp(1f, .46f, moving) * Mathf.Lerp(1f, BelowPlayerArcMultiplier, belowPlayer);
        d.Renderer.enabled = true;
        Draw(ref d);
    }

    private void AdvanceDroplets(float dt)
    {
        for (int i = 0; i < Capacity; i++)
        {
            ref var d = ref droplets[i];
            if (!d.Renderer || !d.Renderer.enabled) continue;
            d.Age += dt;
            if (d.Age >= d.Life) d.Renderer.enabled = false;
            else Draw(ref d);
        }
    }

    private void Draw(ref Droplet d)
    {
        float t = d.Age / d.Life;
        Vector2 point = d.Origin + d.Velocity * d.Age + Vector2.up * (4f * t * (1f - t) * d.Arc);
        point = new Vector2(Mathf.Round(point.x * 16f), Mathf.Round(point.y * 16f)) / 16f;
        d.Renderer.transform.position = new Vector3(point.x, point.y, transform.position.z);
        d.Renderer.transform.localScale = new Vector3(d.Size, d.Size * 1.35f, 1f);
        d.Renderer.color = new Color(.62f, .88f, .96f, Mathf.Lerp(.84f, 0f, t * t));
    }

    private void ResetSpray()
    {
        hasPrevious = false;
        wait = 0f;
        foreach (var droplet in droplets)
            if (droplet.Renderer) droplet.Renderer.enabled = false;
    }

    private void ClearActor()
    {
        actor = null;
        body = null;
        weapon = null;
        feet = null;
        location = null;
        match = default;
        ResetSpray();
    }

    private void OnDisable() => ResetSpray();

    private void OnDestroy()
    {
        if (pixel) Destroy(pixel);
    }
}
