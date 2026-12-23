using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Component nào có phát VFX thì implement interface này để màn hình tải trận
/// biết cần nạp sẵn (prewarm) những prefab VFX nào trước khi vào game.
/// </summary>
public interface IVfxPrewarmProvider
{
    /// <summary>
    /// Thêm các prefab VFX mà component có thể phát vào danh sách.
    /// Thêm cùng một prefab nhiều lần = cần nhiều instance của prefab đó cùng lúc
    /// (ví dụ Spell2 bắn 5 luồng phép một lượt).
    /// </summary>
    void CollectVfxPrefabs(List<GameObject> prefabs);
}
