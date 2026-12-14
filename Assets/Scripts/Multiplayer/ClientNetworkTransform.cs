using Unity.Netcode.Components;
using UnityEngine;

namespace Archea
{
    /// <summary>Owner-authoritative NetworkTransform so each client controls its own player movement without input latency.</summary>
    [DisallowMultipleComponent]
    public class ClientNetworkTransform : NetworkTransform
    {
        protected override bool OnIsServerAuthoritative() => false;

        protected override void Awake()
        {
            AuthorityMode = AuthorityModes.Owner;
            base.Awake();
        }

        private void Reset()
        {
            AuthorityMode = AuthorityModes.Owner;
            SyncPositionX = true;
            SyncPositionY = true;
            SyncPositionZ = false;
            SyncRotAngleX = false;
            SyncRotAngleY = false;
            SyncRotAngleZ = false;
            SyncScaleX = false;
            SyncScaleY = false;
            SyncScaleZ = false;
            Interpolate = true;
        }
    }
}
