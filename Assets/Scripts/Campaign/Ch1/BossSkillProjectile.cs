using System.Collections.Generic;
using UnityEngine;

namespace Archea
{
    /// <summary>
    /// Lightweight runtime driver for pixelfx-backed Boss projectiles, hair-serpents
    /// (airborne dive -> ground slither rush until hitting player or reaching max range),
    /// and floor hazard zones.
    /// Guarantees right-side-up sprite orientation (flipY when flying left, upright horizontal flipX on ground).
    /// </summary>
    public class BossSkillProjectile : MonoBehaviour
    {
        private SpriteRenderer _sr;
        private Vector2 _velocity;
        private float _gravity;
        private float _homingStrength;
        private float _maxSpeed;
        private float _hitRadius;
        private float _lifetime;
        private float _elapsed;
        private int _damage;
        private float _knockback;
        private bool _authoritative;
        private bool _piercePlayers;
        private bool _orientToVelocity;
        private float _floorY;
        private bool _spawnPoolOnFloor;
        private GameObject _poolVfxPrefab;
        private float _poolDuration;
        private float _poolRadius;
        private int _poolTickDamage;

        // 2-Stage Hair-Serpent mode: dives from Medusa's hair -> lands on floor -> slithers along ground (jumpable!)
        private bool _slitherOnFloor;
        private bool _isGroundSlithering;
        private float _groundSlitherSpeed;
        private float _groundSlitherRemainingDist;
        private float _arenaMinX;
        private float _arenaMaxX;

        private Color _impactColor = new Color(0.92f, 0.36f, 0.96f, 1f);
        private DefenseObjectivePoint _objectiveTarget;
        private int _objectiveDamage;
        private bool _hitObjective;
        private readonly HashSet<PlayerController> _hitPlayers = new HashSet<PlayerController>();

        public static GameObject SpawnOneShot(
            GameObject vfxPrefab,
            Vector3 position,
            bool flipX = false,
            float scale = 1f,
            float durationOverride = 0f,
            int sortingOrder = 22,
            Color? tint = null)
        {
            if (!Application.isPlaying || vfxPrefab == null) return null;
            var go = Instantiate(vfxPrefab, position, Quaternion.identity);
            var pfx = go.GetComponent<PixelFxPlayer>();
            if (pfx != null)
            {
                if (durationOverride <= 0f && pfx.loop)
                {
                    pfx.loop = false;
                    pfx.autoDestroy = true;
                }
                pfx.Configure(flipX, sortingOrder, tint, scale, durationOverride);
            }
            else
            {
                go.transform.localScale = new Vector3(flipX ? -scale : scale, scale, 1f);
                Destroy(go, durationOverride > 0.05f ? durationOverride : 1.5f);
            }
            return go;
        }

        public static BossSkillProjectile Spawn(
            GameObject vfxPrefab,
            Vector3 position,
            Vector2 velocity,
            int damage,
            float hitRadius,
            float lifetime,
            bool authoritative,
            float scale = 1f,
            float gravity = 0f,
            float homingStrength = 0f,
            bool piercePlayers = false,
            bool orientToVelocity = true,
            float knockback = 0.8f,
            Color? impactColor = null,
            float floorY = 0.12f,
            bool spawnPoolOnFloor = false,
            GameObject poolVfxPrefab = null,
            float poolDuration = 3.2f,
            float poolRadius = 1.65f,
            int poolTickDamage = 10,
            bool slitherOnFloor = false,
            float groundSlitherSpeed = 13.5f,
            float groundSlitherMaxDist = 30f,
            float arenaMinX = -999f,
            float arenaMaxX = 999f,
            DefenseObjectivePoint objectiveTarget = null,
            int objectiveDamage = 0)
        {
            if (!Application.isPlaying) return null;
            GameObject go;
            if (vfxPrefab != null)
            {
                go = Instantiate(vfxPrefab, position, Quaternion.identity);
                var pfx = go.GetComponent<PixelFxPlayer>();
                if (pfx != null)
                    pfx.Configure(velocity.x < -0.05f && !orientToVelocity, 24, null, scale, lifetime + 0.15f);
            }
            else
            {
                go = new GameObject("BossProjectile");
                go.transform.position = position;
            }

            var proj = go.AddComponent<BossSkillProjectile>();
            proj._sr = go.GetComponent<SpriteRenderer>();
            proj._velocity = velocity;
            proj._maxSpeed = Mathf.Max(2f, velocity.magnitude);
            proj._gravity = gravity;
            proj._homingStrength = homingStrength;
            proj._hitRadius = Mathf.Max(0.35f, hitRadius);
            proj._lifetime = Mathf.Max(0.15f, lifetime);
            proj._damage = damage;
            proj._knockback = knockback;
            proj._authoritative = authoritative;
            proj._piercePlayers = piercePlayers;
            proj._orientToVelocity = orientToVelocity;
            proj._floorY = floorY;
            proj._spawnPoolOnFloor = spawnPoolOnFloor;
            proj._poolVfxPrefab = poolVfxPrefab;
            proj._poolDuration = poolDuration;
            proj._poolRadius = poolRadius;
            proj._poolTickDamage = poolTickDamage;
            proj._slitherOnFloor = slitherOnFloor;
            proj._groundSlitherSpeed = groundSlitherSpeed;
            proj._groundSlitherRemainingDist = groundSlitherMaxDist;
            proj._arenaMinX = arenaMinX;
            proj._arenaMaxX = arenaMaxX;
            proj._objectiveTarget = objectiveTarget;
            proj._objectiveDamage = objectiveDamage;
            if (impactColor.HasValue) proj._impactColor = impactColor.Value;

            proj.UpdateOrientation();
            return proj;
        }

        public static void SpawnHazardPool(
            GameObject poolVfxPrefab,
            Vector3 position,
            float duration,
            float radius,
            int tickDamage,
            bool authoritative,
            float scale = 0.72f)
        {
            if (!Application.isPlaying) return;
            GameObject go = poolVfxPrefab != null
                ? Instantiate(poolVfxPrefab, position, Quaternion.identity)
                : new GameObject("BossHazardPool");
            if (poolVfxPrefab == null) go.transform.position = position;

            var pfx = go.GetComponent<PixelFxPlayer>();
            if (pfx != null)
                pfx.Configure(false, 18, null, scale, duration);

            var hazard = go.AddComponent<BossHazardZone>();
            hazard.Init(duration, radius, tickDamage, authoritative);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _elapsed += dt;
            if (_elapsed >= _lifetime)
            {
                Destroy(gameObject);
                return;
            }

            if (_isGroundSlithering)
            {
                float step = _velocity.x * dt;
                transform.position = new Vector3(transform.position.x + step, _floorY, 0f);
                _groundSlitherRemainingDist -= Mathf.Abs(step);

                // Expire cleanly when reaching max slither range or arena wall
                if (_groundSlitherRemainingDist <= 0f ||
                    transform.position.x <= _arenaMinX ||
                    transform.position.x >= _arenaMaxX)
                {
                    PixelFxPlayer.SpawnImpactBurst(transform.position, _impactColor, false);
                    Destroy(gameObject);
                    return;
                }
            }
            else
            {
                if (_homingStrength > 0f)
                {
                    var target = PlayerRegistry.GetNearestPlayer(transform.position, aliveOnly: true);
                    if (target != null)
                    {
                        Vector2 toTarget = (Vector2)(target.transform.position + Vector3.up * 0.9f - transform.position);
                        if (toTarget.sqrMagnitude > 0.04f)
                        {
                            Vector2 desired = toTarget.normalized * _maxSpeed;
                            _velocity = Vector2.MoveTowards(_velocity, desired, _homingStrength * dt);
                        }
                    }
                }

                if (_gravity > 0f)
                    _velocity.y -= _gravity * dt;

                transform.position += (Vector3)(_velocity * dt);
                UpdateOrientation();

                // Transition airborne Hair-Serpent into low horizontal ground slither on touching dungeon floor!
                if (_slitherOnFloor && transform.position.y <= _floorY && _velocity.y <= 0.05f)
                {
                    _isGroundSlithering = true;
                    float dir = Mathf.Abs(_velocity.x) > 0.1f ? Mathf.Sign(_velocity.x) : 1f;
                    _velocity = new Vector2(dir * _groundSlitherSpeed, 0f);
                    _gravity = 0f;
                    _homingStrength = 0f;
                    transform.position = new Vector3(transform.position.x, _floorY, 0f);
                    transform.rotation = Quaternion.identity;
                    if (_sr != null)
                    {
                        _sr.flipY = false;
                        _sr.flipX = dir < 0f;
                    }
                    PixelFxPlayer.SpawnImpactBurst(transform.position, _impactColor, false);
                }
                else if (_spawnPoolOnFloor && transform.position.y <= _floorY && _velocity.y < 0f)
                {
                    Vector3 splashPos = new Vector3(transform.position.x, _floorY, 0f);
                    PixelFxPlayer.SpawnImpactBurst(splashPos + Vector3.up * 0.25f, _impactColor, false);
                    SpawnHazardPool(_poolVfxPrefab, splashPos, _poolDuration, _poolRadius, _poolTickDamage, _authoritative, 0.70f);
                    Destroy(gameObject);
                    return;
                }
            }

            // Player & DefenseObjective hit detection (server/offline authoritative)
            if (_authoritative)
            {
                if (_objectiveTarget != null && !_hitObjective && !_objectiveTarget.IsDestroyed && _objectiveDamage > 0)
                {
                    float objDx = Mathf.Abs(_objectiveTarget.transform.position.x - transform.position.x);
                    if (objDx <= Mathf.Max(1.6f, _hitRadius + 0.5f))
                    {
                        _hitObjective = true;
                        _objectiveTarget.TakeDamage(_objectiveDamage, transform.position, Vector2.zero);
                        PixelFxPlayer.SpawnImpactBurst(_objectiveTarget.transform.position + Vector3.up * 1.4f, _impactColor, true);
                        CameraShake2D.Shake(0.28f, 0.22f);
                    }
                }

                var players = FindObjectsByType<PlayerController>();
                for (int i = 0; i < players.Length; i++)
                {
                    var p = players[i];
                    if (p == null || p.IsIncapacitated || _hitPlayers.Contains(p)) continue;

                    bool hit;
                    if (_isGroundSlithering)
                    {
                        // Low floor-skimming hitbox so player can cleanly JUMP / DOUBLE-JUMP over the slithering snake!
                        float dx = Mathf.Abs(p.transform.position.x - transform.position.x);
                        hit = dx <= Mathf.Max(1.05f, _hitRadius) && p.transform.position.y <= 1.25f;
                    }
                    else
                    {
                        Vector2 pCenter = (Vector2)p.transform.position + Vector2.up * 0.95f;
                        hit = Vector2.Distance(transform.position, pCenter) <= _hitRadius;
                    }

                    if (hit)
                    {
                        _hitPlayers.Add(p);
                        p.TakeDamage(_damage, transform.position, _knockback);
                        PixelFxPlayer.SpawnImpactBurst(transform.position, _impactColor, false);
                        if (!_piercePlayers)
                        {
                            Destroy(gameObject);
                            return;
                        }
                    }
                }
            }
        }

        private void UpdateOrientation()
        {
            if (!_orientToVelocity || _velocity.sqrMagnitude < 0.01f) return;
            float angle = Mathf.Atan2(_velocity.y, _velocity.x) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, 0f, angle);
            // Flip Y when traveling left so rotated right-facing sprites stay RIGHT-SIDE UP (belly always down, back always up!)
            if (_sr != null)
            {
                _sr.flipX = false;
                _sr.flipY = _velocity.x < -0.05f;
            }
        }
    }

    /// <summary>
    /// Ground floor hazard zone dealing periodic tick damage.
    /// </summary>
    public class BossHazardZone : MonoBehaviour
    {
        private float _duration;
        private float _radius;
        private int _tickDamage;
        private bool _authoritative;
        private float _elapsed;
        private float _nextTick;

        public void Init(float duration, float radius, int tickDamage, bool authoritative)
        {
            _duration = Mathf.Max(0.4f, duration);
            _radius = Mathf.Max(0.6f, radius);
            _tickDamage = Mathf.Max(1, tickDamage);
            _authoritative = authoritative;
            _nextTick = 0.25f;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            if (_elapsed >= _duration)
            {
                Destroy(gameObject);
                return;
            }

            if (!_authoritative || _elapsed < _nextTick) return;
            _nextTick = _elapsed + 0.65f;

            var players = FindObjectsByType<PlayerController>();
            for (int i = 0; i < players.Length; i++)
            {
                var p = players[i];
                if (p == null || p.IsIncapacitated) continue;
                float dx = Mathf.Abs(p.transform.position.x - transform.position.x);
                float dy = Mathf.Abs(p.transform.position.y - transform.position.y);
                if (dx <= _radius && dy <= 1.25f)
                    p.TakeDamage(_tickDamage, transform.position, 0.2f);
            }
        }
    }
}
