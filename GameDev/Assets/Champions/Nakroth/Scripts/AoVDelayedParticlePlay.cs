using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Ensures Animator-delayed ParticleSystems (disabled at t=0 and activated later by an
    /// AnimationClip's m_IsActive curve, such as R slash cross-stars, suipian_men crystal shards,
    /// Stone rock debris, and E dash trail sparks) reliably clear and emit their bursts on activation.
    /// </summary>
    [DisallowMultipleComponent]
    public class AoVDelayedParticlePlay : MonoBehaviour
    {
        private ParticleSystem _ps;

        private void Awake()
        {
            _ps = GetComponent<ParticleSystem>();
        }

        private void OnEnable()
        {
            if (_ps == null)
                _ps = GetComponent<ParticleSystem>();

            if (_ps != null)
            {
                _ps.Clear(false);
                _ps.Play(false);
            }
        }
    }
}
