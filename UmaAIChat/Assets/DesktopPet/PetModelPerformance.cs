using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>
    /// 把服务端回复中的动作与表情标记落到 3D 模型上。
    /// 动作走 UmaContainerCharacter.LoadAnimation（normal / mini 各自的资源名），
    /// 表情 normal 走 FaceEmotionKeyTarget 预设权重，mini 走材质 UV 偏移；
    /// 结束后按当前体型回到 idle，并把表情复位。
    /// </summary>
    public class PetModelPerformance : MonoBehaviour
    {
        private PetConfigData _cfg;
        private int _charaId;
        private Coroutine _restoreCo;
        private Coroutine _faceCo;

        /// <summary>mini_face_type_data 的 eyebrow_l/eyebrow_r/eye_l/eye_r/mouth/cheek 索引。</summary>
        private static readonly Dictionary<string, int[]> MiniFaceOffsets = new Dictionary<string, int[]>
        {
            { "WaraiA",   new[] { 0, 0, 0, 0, 1, 1 } },
            { "WaraiC",   new[] { 0, 0, 9, 9, 1, 1 } },
            { "IkariA",   new[] { 5, 5, 2, 2, 3, 1 } },
            { "KanasiA",  new[] { 3, 3, 2, 2, 3, 1 } },
            { "KomariA",  new[] { 2, 2, 2, 2, 3, 1 } },
            { "OdorokiA", new[] { 7, 7, 1, 1, 0, 1 } },
            { "KusyoA",   new[] { 2, 2, 9, 9, 1, 1 } },
            { "KiriA",    new[] { 4, 4, 6, 6, 1, 1 } },
            { "SleepA",   new[] { 1, 1, 10, 10, 12, 1 } },
            { "HawawaA",  new[] { 2, 2, 12, 12, 11, 1 } },
            { "GuruguruA", new[] { 3, 3, 14, 14, 11, 1 } },
            { "KusyoB",   new[] { 2, 2, 9, 9, 2, 1 } },
            { "PrizeA",   new[] { 0, 0, 12, 12, 2, 1 } },
            { "WaraiB",   new[] { 0, 0, 0, 0, 2, 1 } },
            { "WaraiD",   new[] { 0, 0, 9, 9, 2, 1 } },
            { "WaraiE",   new[] { 0, 0, 9, 9, 17, 1 } },
            { "OdorokiB", new[] { 7, 7, 1, 1, 5, 1 } },
            { "GuruguruB", new[] { 8, 8, 14, 14, 17, 1 } },
            { "GuruguruC", new[] { 8, 8, 14, 14, 9, 1 } },
            { "HarapekoA", new[] { 0, 0, 13, 13, 12, 1 } },
            { "BoobooA",  new[] { 5, 5, 11, 11, 10, 1 } },
            { "SleepB",   new[] { 1, 1, 10, 10, 2, 1 } },
            { "IkariB",   new[] { 5, 5, 2, 2, 5, 1 } },
            { "IkariC",   new[] { 5, 5, 2, 2, 8, 1 } },
            { "IkariD",   new[] { 5, 5, 6, 6, 3, 1 } },
            { "IkariE",   new[] { 5, 5, 6, 6, 4, 1 } },
            { "KomariB",  new[] { 2, 2, 2, 2, 4, 1 } },
            { "KomariC",  new[] { 2, 2, 7, 7, 3, 1 } },
            { "KiriB",    new[] { 5, 5, 6, 6, 1, 1 } },
            { "KiriC",    new[] { 5, 5, 0, 0, 1, 1 } },
            { "KanasiB",  new[] { 3, 3, 2, 2, 13, 1 } },
            { "KanasiC",  new[] { 2, 2, 6, 6, 3, 1 } },
            { "KanasiD",  new[] { 2, 2, 6, 6, 13, 1 } },
            { "KanasiE",  new[] { 2, 2, 3, 3, 4, 1 } },
            { "KanasiF",  new[] { 2, 2, 3, 3, 13, 1 } },
            { "FightA",   new[] { 5, 5, 7, 7, 7, 1 } },
        };

        public void Init(PetConfigData cfg, int charaId)
        {
            _cfg = cfg;
            _charaId = charaId;
        }

        public void SetCharaId(int id)
        {
            _charaId = id;
            StopRestore();
        }

        private void StopRestore()
        {
            if (_restoreCo != null) { StopCoroutine(_restoreCo); _restoreCo = null; }
            if (_faceCo != null) { StopCoroutine(_faceCo); _faceCo = null; }
        }

        private bool _instanceBound;
        private UmaContainerCharacter _instance;

        public void Bind(UmaContainerCharacter instance)
        {
            StopAllCoroutines();
            _restoreCo = _faceCo = null;
            _instanceBound = true;
            _instance = instance;
        }

        private UmaContainerCharacter Container()
        {
            // 即使目标已销毁也不能把动作发给另一位角色。
            if (_instanceBound) return _instance;
            var builder = UmaViewerBuilder.Instance;
            return builder != null ? builder.CurrentUMAContainer : null;
        }

        private static bool IsMini(UmaContainerCharacter container)
        {
            return container != null && container.IsMini;
        }

        /// <summary>被动回复与主动气泡共用；未开启的项服务端不会返回。</summary>
        public void Play(ChatReply reply)
        {
            if (reply == null) return;
            Play(reply.ActionAsset, reply.ActionMiniAsset, reply.FaceAsset, reply.FaceMiniAsset);
        }

        /// <summary>设置页预览：目录项本身携带 normal / mini 两套资源键。</summary>
        public void Preview(PerformanceItem item)
        {
            if (item == null) return;
            if (item.kind == "action") Play(item.asset, item.mini_asset, null, null);
            else Play(null, null, item.asset, item.mini_asset);
        }

        /// <summary>
        /// 自主走动：按当前体型播放指定的走 / 跑循环动作，seconds 后自动回 idle。
        /// 与 Play(ChatReply) 共用同一套动作加载与复位链路。
        /// </summary>
        public void PlayHold(string action, string miniAction, float seconds)
        {
            var container = Container();
            if (container == null) return;
            bool mini = IsMini(container);
            string motion = mini ? miniAction : action;
            if (string.IsNullOrEmpty(motion)) return;
            StopMotionRestore();
            LoadMotion(container, motion);
            _restoreCo = StartCoroutine(RestoreAfter(Mathf.Max(0.5f, seconds), container, mini));
        }

        /// <summary>走动被打断或模式切换时立即回 idle，不等动作计时器。</summary>
        public void RestoreIdle()
        {
            var container = Container();
            if (container == null) return;
            StopMotionRestore();
            LoadMotion(container, IdleAsset(IsMini(container)));
        }

        /// <summary>只取消动作复位，不打断表情复位协程。</summary>
        private void StopMotionRestore()
        {
            if (_restoreCo != null) { StopCoroutine(_restoreCo); _restoreCo = null; }
        }

        private string IdleAsset(bool mini)
        {
            return mini
                ? $"3d/motion/mini/event/body/chara/chr{_charaId}_00/anm_min_eve_chr{_charaId}_00_idle01_loop"
                : $"3d/motion/event/body/chara/chr{_charaId}_00/anm_eve_chr{_charaId}_00_idle01_loop";
        }

        private void Play(string action, string miniAction, string face, string miniFace)
        {
            var container = Container();
            if (container == null) return;
            bool mini = IsMini(container);
            string motion = mini ? miniAction : action;
            string expression = mini ? miniFace : face;
            StopRestore();
            if (!string.IsNullOrEmpty(motion)) LoadMotion(container, motion);
            if (!string.IsNullOrEmpty(expression))
                StartCoroutine(ApplyFaceNextFrame(container, mini, expression));
            float actionSeconds = _cfg != null ? Mathf.Max(1f, _cfg.PerformanceActionSeconds) : 4f;
            float faceSeconds = _cfg != null ? Mathf.Max(1f, _cfg.PerformanceFaceSeconds) : 8f;
            if (!string.IsNullOrEmpty(motion))
                _restoreCo = StartCoroutine(RestoreAfter(actionSeconds, container, mini));
            if (!string.IsNullOrEmpty(expression))
                _faceCo = StartCoroutine(ResetFaceAfter(faceSeconds, container, mini));
        }

        internal UmaAssetManager.BundleOwner Owner;

        private void LoadMotion(UmaContainerCharacter container, string name)
        {
            var main = UmaViewerMain.Instance;
            if (main == null || main.AbList == null) return;
            UmaDatabaseEntry entry;
            if (!main.AbList.TryGetValue(name, out entry) || entry == null) return;
            try
            {
                UmaAssetManager.WithOwner(Owner, () =>
                {
                    UmaAssetManager.LoadAssetBundle(entry);
                    container.LoadAnimation(entry);
                });
                PetLog.Write("Performance motion: " + name);
            }
            catch (Exception e)
            {
                PetLog.Write("WARN: performance motion failed: " + e.Message);
            }
        }

        private static IEnumerator ApplyFaceNextFrame(UmaContainerCharacter container, bool mini, string label)
        {
            yield return null;
            yield return null;
            if (container == null) yield break;
            ApplyFace(container, mini, label);
        }

        private static void ApplyFace(UmaContainerCharacter container, bool mini, string label)
        {
            try
            {
                if (mini) ApplyMiniFace(container, label);
                else ApplyNormalFace(container, label);
                PetLog.Write("Performance face: " + label + (mini ? " (mini)" : ""));
            }
            catch (Exception e)
            {
                PetLog.Write("WARN: performance face failed: " + e.Message);
            }
        }

        private static void ApplyNormalFace(UmaContainerCharacter container, string label)
        {
            var target = container.FaceEmotionKeyTarget;
            if (target == null || target.FaceEmotionKey == null) return;
            var data = target.FaceEmotionKey.FirstOrDefault(e => e.label == label);
            if (data == null) return;
            foreach (var e in target.FaceEmotionKey) e.weight = 0f;
            target.ChangeEmotionWeight(data, 1f);
        }

        private static void ApplyMiniFace(UmaContainerCharacter container, string label)
        {
            int[] v;
            if (!MiniFaceOffsets.TryGetValue(label, out v) || v.Length < 5) return;
            var renderers = container.GetComponentsInChildren<MeshRenderer>();
            Material eye = Mat(renderers, "M_Eye"), mouth = Mat(renderers, "M_Mouth");
            Material mayuL = Mat(renderers, "M_Mayu_L"), mayuR = Mat(renderers, "M_Mayu_R");
            // 与 LoadFacialPanelsMini 一致：Eye_R_Select 写 xy，Eye_L_Select 写 zw。
            if (eye != null)
                eye.SetVector("_UVOffset", new Vector4(
                    0.25f * (v[3] % 4), -0.125f * (v[3] / 4),
                    0.25f * (v[2] % 4), -0.125f * (v[2] / 4)));
            if (mouth != null)
                mouth.mainTextureOffset = new Vector2(0.25f * (v[4] % 4), -0.125f * (v[4] / 4));
            if (mayuL != null)
                mayuL.mainTextureOffset = new Vector2(0.25f * (v[0] % 4), -0.25f * (v[0] / 4));
            if (mayuR != null)
                mayuR.mainTextureOffset = new Vector2(0.25f * (v[1] % 4), -0.25f * (v[1] / 4));
        }

        private static Material Mat(IEnumerable<MeshRenderer> renderers, string name)
        {
            var r = renderers.FirstOrDefault(x => x != null && x.gameObject.name.Equals(name));
            return r != null ? r.material : null;
        }

        private IEnumerator RestoreAfter(float seconds, UmaContainerCharacter container, bool mini)
        {
            yield return new WaitForSeconds(seconds);
            if (container == null || Container() != container) yield break;
            LoadMotion(container, IdleAsset(mini));
            _restoreCo = null;
        }

        private IEnumerator ResetFaceAfter(float seconds, UmaContainerCharacter container, bool mini)
        {
            yield return new WaitForSeconds(seconds);
            if (container == null || Container() != container) yield break;
            try
            {
                if (mini) ApplyMiniFace(container, "WaraiA");
                else
                {
                    var target = container.FaceEmotionKeyTarget;
                    if (target != null && target.FaceEmotionKey != null)
                    {
                        foreach (var e in target.FaceEmotionKey) e.weight = 0f;
                        target.FaceDrivenKeyTarget.ClearAllWeights();
                        target.FaceDrivenKeyTarget.ChangeMorph();
                    }
                }
            }
            catch (Exception e) { PetLog.Write("WARN: face reset failed: " + e.Message); }
            _faceCo = null;
        }
    }
}
