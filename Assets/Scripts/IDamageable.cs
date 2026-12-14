using UnityEngine;

namespace Archea
{
    public interface IDamageable
    {
        bool TakeDamage(int amount, Vector2 attackerPos, Vector2 knockback);
    }
}
