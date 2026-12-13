#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DesktopPet.Editor
{
    /// <summary>只读诊断：确认 InputField / Image 的事件接口，供输入框滚动设计核对。</summary>
    public static class PetUiProbe
    {
        [MenuItem("DesktopPet/Probe UI Interfaces")]
        public static void Probe()
        {
            foreach (var t in new[] { typeof(InputField), typeof(Image), typeof(ScrollRect) })
            {
                var ifaces = t.GetInterfaces().Where(i => typeof(IEventSystemHandler).IsAssignableFrom(i))
                    .Select(i => i.Name).Distinct().OrderBy(x => x).ToArray();
                Debug.Log("[Probe] " + t.Name + " => " + string.Join(",", ifaces));
            }
            Debug.Log("[Probe] Image.Raycast declared=" + typeof(Image).GetMethod("Raycast").DeclaringType.Name);
        }
    }
}
#endif
