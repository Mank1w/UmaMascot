#if PET_DUAL_P0 || UNITY_EDITOR
using System.Collections;
using UnityEngine;

namespace DesktopPet
{
    internal sealed partial class PetDualPrototype
    {
        private IEnumerator Probe()
        {
            var a = _actors[0];
            var b = _actors[1];
            yield return new WaitForSecondsRealtime(0.7f);
            if (!SyncDesktopSize()) { Fail("backbuffer vs desktop"); yield break; }
            if (a.Model == b.Model || a.Model.OverrideController == b.Model.OverrideController ||
                !VisiblePixels(a) || !VisiblePixels(b)) { Fail("model isolation"); yield break; }

            bool left = PetDualRegion.Hits(a.Area.center), right = PetDualRegion.Hits(b.Area.center);
            bool gap = PetDualRegion.Hits((a.Area.center + b.Area.center) / 2);
            PetLog.Write("Dual hit left=" + left + " right=" + right + " gap=" + gap);
            if (!left || !right || gap || Hit(a.Area.center) != a || Hit(b.Area.center) != b)
            { Fail("desktop hit"); yield break; }

            var home = a.Position;
            var fixedPosition = b.Position;
            var partner = b.Model;
            var before = partner.OverrideController["clip_2"];
            Pointer(EventType.MouseDown, 0, a.Area.center);
            Pointer(EventType.MouseDrag, 0, new Vector2(0, _work.height));
            Pointer(EventType.MouseUp, 0, new Vector2(0, _work.height));
            if (_held != null || a.Position != new Vector2(0, _work.height - a.Size.y) || b.Position != fixedPosition)
            { Fail("drag"); yield break; }
            Menu(a);
            yield return new WaitForSecondsRealtime(0.3f);
            if (!PetDualRegion.Hits(a.Area.center) || PetDualRegion.Hits(home + a.Size / 2) ||
                !PetDualRegion.Hits(_menuRect.center) || !PetDualRegion.Hits(b.Area.center))
            { Fail("edge menu"); yield break; }
            CloseMenu();
            a.MoveTo(home, _work.size);
            a.Walk(_work.size, false);
            yield return new WaitForSecondsRealtime(0.45f);
            if (a.Position == home || b.Position != fixedPosition || partner.OverrideController["clip_2"] != before ||
                !a.Model.OverrideController["clip_2"].name.Contains("walk")) { Fail("walk"); yield break; }
            a.Stop();
            a.Greet(false);
            b.Greet(true);
            yield return new WaitForSecondsRealtime(0.3f);
            if (!a.Model.OverrideController["clip_2"].name.Contains("hello") ||
                !partner.OverrideController["clip_2"].name.Contains("clap")) { Fail("independent motions"); yield break; }
            yield return new WaitForSecondsRealtime(4.5f);
            if (!a.Model.OverrideController["clip_2"].name.Contains("idle") ||
                !partner.OverrideController["clip_2"].name.Contains("idle")) { Fail("idle"); yield break; }
            PetLog.Write("Dual walk, greeting, clap and idle OK");
            var original = a.Model;
            yield return a.Load(a.Mini, true);
            if (original == a.Model || b.Model != partner || !VisiblePixels(b)) { Fail("costume"); yield break; }
            Remove(a);
            yield return new WaitForSecondsRealtime(0.25f);
            if (PetDualRegion.Hits(a.Area.center) || !PetDualRegion.Hits(b.Area.center)) { Fail("remove"); yield break; }
            Locate(a);
            View(a);
            yield return new WaitForSecondsRealtime(0.25f);
            if (!PetDualRegion.Hits(_work.size / 2) || b.Visible) { Fail("viewer"); yield break; }
            View(null);
            if (PetTrayIcon.IsRunning)
            {
                Hide(true);
                yield return new WaitForSecondsRealtime(0.25f);
                if (PetWindowStyle.IsMainWindowVisible()) { Fail("tray hide"); yield break; }
                Hide(false);
            }
            yield return a.Load(false);
            yield return new WaitForSecondsRealtime(0.6f);
            if (a.Mini || !b.Mini || b.Model != partner || b.Position != fixedPosition ||
                !VisiblePixels(a) || !VisiblePixels(b) || !PetDualRegion.Hits(b.Area.center))
            { Fail("mixed models"); yield break; }
            PetLog.Write("DUAL_PASS mixed, swap, remove, preview, tray=" + PetTrayIcon.IsRunning);
            Application.Quit();
        }

        private static bool VisiblePixels(PetDualActor actor)
        {
            var prior = RenderTexture.active;
            var texture = actor.Camera.targetTexture;
            var read = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = texture;
                read.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                var pixels = read.GetPixels32();
                int clear = 0, solid = 0;
                foreach (var p in pixels)
                {
                    if (p.a == 0) clear++;
                    if (p.a > 200 && p.r + p.g + p.b > 30) solid++;
                }
                PetLog.Write("Dual pixels " + actor.Info.Id + ": solid=" + solid + " clear=" + clear);
                return solid > pixels.Length / 50 && clear > pixels.Length / 10;
            }
            finally
            {
                RenderTexture.active = prior;
                Destroy(read);
            }
        }
    }
}
#endif
