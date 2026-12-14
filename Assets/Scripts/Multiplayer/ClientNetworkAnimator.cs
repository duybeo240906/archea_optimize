using Unity.Netcode.Components;
using UnityEngine;

namespace Archea
{
    /// <summary>Owner-authoritative NetworkAnimator replicating player locomotion and combat animation triggers.</summary>
    [DisallowMultipleComponent]
    public class ClientNetworkAnimator : NetworkAnimator
    {
        protected override bool OnIsServerAuthoritative() => false;

        protected override void Awake()
        {
            AuthorityMode = AuthorityModes.Owner;
            if (Animator == null)
                Animator = GetComponent<Animator>();
            base.Awake();
        }

        private void Reset()
        {
            AuthorityMode = AuthorityModes.Owner;
        }
    }
}
