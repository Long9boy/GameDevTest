using System.Collections.Generic;
using UnityEngine;

namespace Nakroth15010
{
    /// <summary>
    /// Lightweight sequential mesh frame player replacing AoV's stripped MeshSequence MonoBehaviour
    /// (used on Huicheng_tongyong_01 -> trail0_01 children '1'..'9').
    /// </summary>
    public class AoVMeshSequence : MonoBehaviour
    {
        public float fps = 24f;
        public bool loop = true;

        private readonly List<GameObject> _frames = new List<GameObject>();
        private float _timer;
        private int _currentIndex = -1;

        private void Awake()
        {
            CacheFrames();
            ShowFrame(0);
        }

        private void OnEnable()
        {
            _timer = 0f;
            if (_frames.Count == 0)
                CacheFrames();
            ShowFrame(0);
        }

        private void CacheFrames()
        {
            _frames.Clear();
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                if (child.GetComponent<MeshRenderer>() != null || child.GetComponent<SkinnedMeshRenderer>() != null)
                    _frames.Add(child.gameObject);
            }
            // Sort numeric child names ("1", "2", ..., "9") in ascending order
            _frames.Sort((a, b) =>
            {
                bool pa = int.TryParse(a.name, out int ia);
                bool pb = int.TryParse(b.name, out int ib);
                if (pa && pb) return ia.CompareTo(ib);
                return string.CompareOrdinal(a.name, b.name);
            });
        }

        private void Update()
        {
            if (_frames.Count <= 1 || fps <= 0f) return;
            _timer += Time.deltaTime;
            int idx = Mathf.FloorToInt(_timer * fps);
            if (loop)
                idx %= _frames.Count;
            else
                idx = Mathf.Clamp(idx, 0, _frames.Count - 1);

            if (idx != _currentIndex)
                ShowFrame(idx);
        }

        private void ShowFrame(int idx)
        {
            _currentIndex = idx;
            for (int i = 0; i < _frames.Count; i++)
            {
                if (_frames[i] != null)
                    _frames[i].SetActive(i == idx);
            }
        }
    }
}
