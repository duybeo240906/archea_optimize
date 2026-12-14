using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Crescent Sword Wave ("Nguyệt Trảm") projectile powered by pixelfx crescent_wave sprite sheet.
    /// Flies straight along facing direction, pierces multiple enemies (hitting each once), stops on ground/walls,
    /// and runs damage calculation strictly on Server while all peers render crisp 25fps pixel VFX.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class CrescentWaveProjectile : MonoBehaviour
    {
        public Sprite[] frames;
        public float fps = 25f;
        public float speed = 15f;
        public float maxDistance = 10f;
        public int direction = 1;
        public int damage = 3;
        public ulong casterClientId;
        public bool isServerAuthority = true;
        public LayerMask enemyLayer;
        public LayerMask groundLayer;
        public Vector2 hitBoxSize = new Vector2(1.9f, 2.9f);
        public Vector2 hitBoxOffset = new Vector2(0.25f, 0f);

        public System.Action<Vector3> OnServerHitCallback;

        private SpriteRenderer _sr;
        private float _elapsed;
        private float _traveled;
        private bool _dissipating;
        private float _dissipateTimer;
        private const float DissipateDuration = 0.14f;
        private readonly HashSet<IDamageable> _hitTargets = new HashSet<IDamageable>();

        public static CrescentWaveProjectile Spawn(
            Sprite[] sheetFrames,
            Vector3 origin,
            int dir,
            float moveSpeed,
            float range,
            int dmg,
            ulong ownerClientId,
            bool serverAuthority,
            LayerMask enemies,
            LayerMask ground,
            System.Action<Vector3> onHit = null)
        {
            var go = new GameObject("VFX_CrescentWave");
            go.transform.position = origin;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 15;
            if (sheetFrames != null && sheetFrames.Length > 0)
                sr.sprite = sheetFrames[0];
            sr.flipX = dir < 0;

            var proj = go.AddComponent<CrescentWaveProjectile>();
            proj.frames = sheetFrames;
            proj.direction = dir >= 0 ? 1 : -1;
            proj.speed = moveSpeed;
            proj.maxDistance = range;
            proj.damage = dmg;
            proj.casterClientId = ownerClientId;
            proj.isServerAuthority = serverAuthority;
            proj.enemyLayer = enemies.value != 0 ? enemies : LayerMask.GetMask("Enemy");
            proj.groundLayer = ground.value != 0 ? ground : LayerMask.GetMask("Ground");
            proj.OnServerHitCallback = onHit;
            return proj;
        }

        private void Awake()
        {
            _sr = GetComponent<SpriteRenderer>();
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;

            if (frames != null && frames.Length > 0)
            {
                int idx = Mathf.FloorToInt(_elapsed * fps) % frames.Length;
                _sr.sprite = frames[idx];
            }

            if (_dissipating)
            {
                _dissipateTimer += Time.deltaTime;
                float u = Mathf.Clamp01(_dissipateTimer / DissipateDuration);
                var c = _sr.color;
                c.a = 1f - u;
                _sr.color = c;
                transform.position += Vector3.right * (direction * speed * 0.25f * Time.deltaTime);
                if (_dissipateTimer >= DissipateDuration)
                    Destroy(gameObject);
                return;
            }

            float step = speed * Time.deltaTime;

            // Check solid wall ahead along groundLayer before moving through thin walls
            Vector2 probeOrigin = (Vector2)transform.position;
            var wallHit = Physics2D.Raycast(probeOrigin, Vector2.right * direction, step + 0.45f, groundLayer);
            if (wallHit.collider != null && Mathf.Abs(wallHit.normal.y) < 0.55f)
            {
                transform.position = new Vector3(wallHit.point.x - direction * 0.15f, transform.position.y, transform.position.z);
                BeginDissipate();
                return;
            }

            transform.position += Vector3.right * (direction * step);
            _traveled += step;

            // Server-only authoritative piercing hit detection (No Friendly Fire!)
            if (isServerAuthority)
                CheckPiercingHits();

            if (_traveled >= maxDistance)
                BeginDissipate();
        }

        private void CheckPiercingHits()
        {
            Vector2 center = (Vector2)transform.position + new Vector2(hitBoxOffset.x * direction, hitBoxOffset.y);
            var hits = Physics2D.OverlapBoxAll(center, hitBoxSize, 0f, enemyLayer);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].GetComponentInParent<PlayerController>() != null) continue;
                var target = hits[i].GetComponentInParent<IDamageable>();
                if (target == null || _hitTargets.Contains(target)) continue;

                _hitTargets.Add(target);
                Vector2 kb = new Vector2(direction * 5.8f, 2.4f);

                bool landed = false;
                if (target is EnemyBase eb)
                    landed = eb.TakeDamageServer(damage, transform.position, kb, casterClientId);
                else if (target is MinotaurBoss boss)
                    landed = boss.TakeDamageServer(damage, transform.position, kb, casterClientId);
                else
                    landed = target.TakeDamage(damage, transform.position, kb);

                if (landed)
                    OnServerHitCallback?.Invoke(hits[i].bounds.center);
            }
        }

        private void BeginDissipate()
        {
            if (_dissipating) return;
            _dissipating = true;
            _dissipateTimer = 0f;
        }
    }
}
