using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DesktopPet
{
    /// <summary>
    /// 仅查看器模式生效的模型交互：左键拖动水平旋转模型、滚轮缩放、单击模型播放互动动作。
    /// 相机固定朝向，旋转施加在模型根节点上；缩放到最近端时镜头抬向脸部，
    /// 最远端保持全身构图，因此模型最小时脚与头都完整可见。
    /// </summary>
    public class PetViewerInteraction : MonoBehaviour
    {
        private PetConfigData _cfg;
        private PetRuntime _runtime;
        private float _yaw;
        private float _distance;
        private Vector2 _downPos;
        private bool _downOnModel;
        private bool _dragging;
        private Coroutine _actionCo;
        private Transform _lastContainer;
        private int _charaId;

        public void Init(PetConfigData cfg, PetRuntime runtime)
        {
            _cfg = cfg;
            _runtime = runtime;
            _charaId = cfg.CharaId;
            _yaw = 0f;
            _distance = Mathf.Clamp(cfg.CameraNormalZ, cfg.ViewerZoomMin, cfg.ViewerZoomMax);
        }

        /// <summary>当前查看器相机 y，供 PetRuntime 在切换模式的同一帧保持一致构图。</summary>
        public float CurrentCameraY { get { return ComputeCameraY(_distance); } }
        public float CurrentCameraZ { get { return _distance; } }

        /// <summary>
        /// 缩放前一半（从最远到默认距离）沿用全身构图，脚不被裁；
        /// 继续拉近时平滑把相机抬到 ViewerFaceY，脸部趋于屏幕中心，脚允许出画。
        /// </summary>
        private float ComputeCameraY(float distance)
        {
            if (_cfg == null || _cfg.ViewerZoomMax <= _cfg.ViewerZoomMin)
                return _cfg != null ? _cfg.CameraNormalY : 0.7f;

            float t = Mathf.InverseLerp(_cfg.ViewerZoomMax, _cfg.ViewerZoomMin, distance);
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.5f) * 2f));
            return Mathf.Lerp(_cfg.CameraNormalY, _cfg.ViewerFaceY, k);
        }

        private void Update()
        {
            if (_cfg == null || _runtime == null) return;
            if (_runtime.Mode != PetMode.Viewer || _runtime.IsLoading) return;

            var cam = Camera.main;
            var builder = UmaViewerBuilder.Instance;
            var container = builder != null ? builder.CurrentUMAContainer : null;
            var custom = _runtime.CustomModel;
            Transform root = custom != null ? custom.transform : container != null ? container.transform : null;
            if (cam == null || root == null) return;

            if (custom == null) DisableEyeTrackingOnce(container);

            bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (!overUI && Input.GetMouseButtonDown(0))
            {
                _downPos = Input.mousePosition;
                _downOnModel = HitModel(Input.mousePosition, root);
                _dragging = false;
            }

            if (_downOnModel && Input.GetMouseButton(0))
            {
                float dx = Input.GetAxis("Mouse X");
                if (Mathf.Abs(dx) > 0.001f)
                {
                    _dragging = true;
                    // 相机朝 -Z 看，屏幕右方向为世界 -X；yaw 增大时模型正面转向 +X（屏幕左）。
                    // 因此鼠标左移（dx<0）需让 yaw 增大，模型才跟着往左转。
                    float sign = _cfg.ViewerYawInvert ? 1f : -1f;
                    _yaw += dx * _cfg.ViewerYawSpeed * sign;
                }
            }

            if (Input.GetMouseButtonUp(0))
            {
                // 位移未超过阈值视为点击，播放互动动作；拖动则只旋转。
                if (_downOnModel && !_dragging &&
                    ((Vector2)Input.mousePosition - _downPos).sqrMagnitude < 100f)
                {
                    if (custom != null) custom.Trigger("Click");
                    else PlayClickAction(container);
                }
                _downOnModel = false;
                _dragging = false;
            }

            float scroll = Input.mouseScrollDelta.y;
            if (!overUI && Mathf.Abs(scroll) > 0.001f)
            {
                _distance = Mathf.Clamp(_distance - scroll * _cfg.ViewerZoomSpeed,
                    _cfg.ViewerZoomMin, _cfg.ViewerZoomMax);
            }

            root.rotation = Quaternion.Euler(0f, _yaw, 0f);

            // 最远端保持全身构图（脚完整）；拉近时相机 y 抬向脸部，脚压出画面属预期。
            cam.transform.position = new Vector3(_cfg.ViewerCameraX, ComputeCameraY(_distance), _distance);
            cam.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            cam.fieldOfView = _cfg.CameraFov;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = PetTheme.ViewerBackdrop;
        }

        /// <summary>模型重建后关掉眼追踪 / IK，否则旋转时头会持续追随相机。</summary>
        private void DisableEyeTrackingOnce(UmaContainerCharacter container)
        {
            if (container.transform == _lastContainer) return;
            _lastContainer = container.transform;
            try
            {
                var method = container.GetType().GetMethod("SetEyeTracking");
                if (method != null) method.Invoke(container, new object[] { false });
            }
            catch (Exception) { }
            foreach (var mb in container.GetComponents<MonoBehaviour>())
            {
                if (mb != null && mb.GetType().Name == "BipedIK") mb.enabled = false;
            }
        }

        /// <summary>Renderer.bounds 射线 + 屏幕 AABB 兜底，不依赖 Collider / PhysicsRaycaster。</summary>
        private bool HitModel(Vector2 screenPos, Transform container)
        {
            Bounds bounds = default(Bounds);
            bool initialized = false;
            foreach (var r in container.GetComponentsInChildren<Renderer>())
            {
                if (r == null || !r.enabled) continue;
                if (!initialized) { bounds = r.bounds; initialized = true; }
                else bounds.Encapsulate(r.bounds);
            }
            if (!initialized) return false;

            float distance;
            if (bounds.IntersectRay(Camera.main.ScreenPointToRay(screenPos), out distance)) return true;

            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, 0f);
            Vector3 max = new Vector3(float.MinValue, float.MinValue, 0f);
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = Camera.main.WorldToScreenPoint(new Vector3(
                    (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (i & 4) == 0 ? bounds.min.z : bounds.max.z));
                if (p.z < 0f) return false;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y).Contains(screenPos);
        }

        private void PlayClickAction(UmaContainerCharacter container)
        {
            var main = UmaViewerMain.Instance;
            if (main == null) return;

            var keys = _cfg.ClickActionKeywords ?? new string[0];
            var candidates = main.AbMotions
                .Where(m => m != null && m.Name != null &&
                            m.Name.StartsWith("3d/motion/event/body/type00/anm_eve_type00_") &&
                            m.Name.EndsWith("_loop") &&
                            !m.Name.Contains("mirror") &&
                            keys.Any(k => m.Name.Contains(k)))
                .Take(32)
                .ToList();

            UmaDatabaseEntry entry = null;
            if (candidates.Count > 0)
                entry = candidates[UnityEngine.Random.Range(0, candidates.Count)];
            if (entry == null)
            {
                main.AbList.TryGetValue(
                    $"3d/motion/event/body/chara/chr{_charaId}_00/anm_eve_chr{_charaId}_00_mot01_loop",
                    out entry);
            }
            if (entry == null) return;

            try
            {
                UmaAssetManager.LoadAssetBundle(entry);
                container.LoadAnimation(entry);
                PetLog.Write("ClickAction: " + entry.Name);
            }
            catch (Exception e)
            {
                PetLog.Write("WARN: click action failed: " + e.Message);
            }

            if (_actionCo != null) StopCoroutine(_actionCo);
            _actionCo = StartCoroutine(ReturnToIdle(container));
        }

        private IEnumerator ReturnToIdle(UmaContainerCharacter container)
        {
            yield return new WaitForSeconds(Mathf.Max(1f, _cfg.ClickActionSeconds));
            var main = UmaViewerMain.Instance;
            if (main == null || container == null) yield break;
            if (main.AbList.TryGetValue(
                $"3d/motion/event/body/chara/chr{_charaId}_00/anm_eve_chr{_charaId}_00_idle01_loop",
                out var idle))
            {
                try
                {
                    UmaAssetManager.LoadAssetBundle(idle);
                    container.LoadAnimation(idle);
                }
                catch (Exception e)
                {
                    PetLog.Write("WARN: idle restore failed: " + e.Message);
                }
            }
            _actionCo = null;
        }

        /// <summary>切换模型后同步角色 id，互动动作与 idle 恢复才不会沿用上一位角色。</summary>
        public void SetCharaId(int id)
        {
            _charaId = id;
            _yaw = 0f;
            _distance = Mathf.Clamp(_cfg.CameraNormalZ, _cfg.ViewerZoomMin, _cfg.ViewerZoomMax);
            if (_actionCo != null)
            {
                StopCoroutine(_actionCo);
                _actionCo = null;
            }
        }

        public void ResetRotation()
        {
            _yaw = 0f;
        }
    }
}
