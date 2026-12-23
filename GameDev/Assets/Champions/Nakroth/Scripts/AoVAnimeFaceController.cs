using System.Collections.Generic;
using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Tracks Bip001 Head bone orientation every frame and pushes _FaceForwardWS and _FaceRightWS
    /// to AoV/URP AnimeToon face renderers so the 2D Anime Face SDF shadow follows head animations cleanly.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class AoVAnimeFaceController : MonoBehaviour
    {
        public Transform headBone;
        [Tooltip("True for 3ds Max Bip001 Head bones (+Y = face forward, -Z = face right).")]
        public bool useBipedHeadAxes = true;

        private static readonly int PropFaceForwardWS = Shader.PropertyToID("_FaceForwardWS");
        private static readonly int PropFaceRightWS = Shader.PropertyToID("_FaceRightWS");

        private readonly List<Renderer> _faceRenderers = new List<Renderer>();
        private MaterialPropertyBlock _mpb;

        private void OnEnable()
        {
            _mpb = new MaterialPropertyBlock();
            AutoBind();
            UpdateFaceVectors();
        }

        private void LateUpdate()
        {
            if (headBone == null || _faceRenderers.Count == 0)
                AutoBind();
            UpdateFaceVectors();
        }

        private void AutoBind()
        {
            if (headBone == null)
            {
                Transform[] all = GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].name == "Bip001 Head")
                    {
                        headBone = all[i];
                        break;
                    }
                }
            }

            _faceRenderers.Clear();
            SkinnedMeshRenderer[] smrs = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                SkinnedMeshRenderer smr = smrs[i];
                if (smr == null || smr.gameObject.hideFlags.HasFlag(HideFlags.DontSave)) continue;
                Material mat = smr.sharedMaterial;
                if (mat != null && mat.shader != null && mat.shader.name.Contains("AnimeToon")
                    && (smr.name.Contains("Skin") || mat.name.Contains("Face")))
                {
                    _faceRenderers.Add(smr);
                }
            }
        }

        private void UpdateFaceVectors()
        {
            if (_faceRenderers.Count == 0) return;

            Vector3 fwdWS;
            Vector3 rightWS;
            if (headBone != null && useBipedHeadAxes)
            {
                // Verified from 15010_HanXin_Show1 Bip001 Head bind pose:
                // headBone.up points straight out the nose (+HeroZ), -headBone.forward points to UV-left cheek (+HeroX)
                fwdWS = headBone.up;
                rightWS = -headBone.forward;
            }
            else if (headBone != null)
            {
                fwdWS = headBone.forward;
                rightWS = headBone.right;
            }
            else
            {
                fwdWS = transform.forward;
                rightWS = transform.right;
            }

            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _mpb.SetVector(PropFaceForwardWS, new Vector4(fwdWS.x, fwdWS.y, fwdWS.z, 0f));
            _mpb.SetVector(PropFaceRightWS, new Vector4(rightWS.x, rightWS.y, rightWS.z, 0f));

            for (int i = 0; i < _faceRenderers.Count; i++)
            {
                if (_faceRenderers[i] != null)
                    _faceRenderers[i].SetPropertyBlock(_mpb);
            }
        }
    }
}
