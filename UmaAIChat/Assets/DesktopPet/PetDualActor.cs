#if PET_DUAL_P0 || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    // 一个槽位独占小相机、材质、动画状态和展示矩形。移出时释放模型及渲染纹理。
    internal sealed class PetDualActor
    {
        public readonly PetCharaInfo Info;
        public readonly RawImage Image;
        public readonly Camera Camera;
        public readonly Vector2 Size;
        public UmaContainerCharacter Model { get; private set; }
        public Vector2 Position;
        public bool Wander;
        public bool Loading { get; private set; }
        public bool Moving { get; private set; }
        public bool Present { get; private set; } = true;
        public Rect Area => new Rect(Position, Size);
        public bool Mini => Model != null && Model.IsMini;
        public bool Visible => Image.gameObject.activeSelf;

        private readonly PetConfigData _cfg;
        private readonly PetModelPerformance _motion;
        private readonly Dictionary<string, UmaContainerCharacter> _models = new Dictionary<string, UmaContainerCharacter>();
        private readonly int _layer;
        private Vector2 _target;
        private float _speed, _yaw, _nextWalk;
        private Quaternion _front;
        private int _outfit;
        public string Costume => (Mini ? Info.MiniCostumes : Info.Costumes)[_outfit];
        public void Face(float direction)
        {
            if (Model) Model.transform.rotation = direction == 0 ? _front :
                Quaternion.Euler(0, -direction * 65 * (_cfg.WanderYawInvert ? -1 : 1), 0);
        }

        public void EndSocial()
        {
            Face(0);
            _motion.RestoreIdle();
            Stop();
        }


        public PetDualActor(PetCharaInfo info, int index, PetConfigData cfg, Transform canvas)
        {
            Info = info;
            _cfg = cfg;
            _layer = 26 + index;
            Wander = cfg.WanderEnabled;
            Size = new Vector2(Mathf.Clamp(cfg.PetWindowWidth, 100, 320), Mathf.Clamp(cfg.PetWindowHeight, 120, 400));
            var root = PetTheme.Node(canvas, info.DisplayName);
            Image = root.gameObject.AddComponent<RawImage>();
            Image.raycastTarget = false;
            _motion = canvas.gameObject.AddComponent<PetModelPerformance>();
            _motion.Init(cfg, info.Id);
            _motion.Owner = new UmaAssetManager.BundleOwner();
            var view = new GameObject("Portrait " + info.Id);
            view.transform.SetParent(canvas.parent, false);
            Camera = view.AddComponent<Camera>();
            Camera.enabled = false;
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = Color.clear;
            Camera.allowHDR = Camera.allowMSAA = false;
            Camera.cullingMask = 1 << _layer;
            Camera.nearClipPlane = 0.05f;
            Camera.farClipPlane = 10f;
            Camera.fieldOfView = cfg.CameraFov;
            Camera.transform.rotation = Quaternion.Euler(0, 180, 0);
            ResizeTarget(2);
            Image.gameObject.SetActive(false);
        }

        private void ResizeTarget(int factor)
        {
            var old = Camera.targetTexture;
            Camera.targetTexture = new RenderTexture((int)Size.x * factor, (int)Size.y * factor, 24, RenderTextureFormat.ARGB32);
            Image.texture = Camera.targetTexture;
            if (old)
            {
                old.Release();
                UnityEngine.Object.Destroy(old);
            }
        }

        public IEnumerator Load(bool mini, bool change = false, string saved = null)
        {
            if (Loading) yield break;
            mini &= Info.HasMini;
            var options = mini ? Info.MiniCostumes : Info.Costumes;
            if (options.Count == 0) yield break;
            int outfit = change ? (_outfit + 1) % options.Count : Mathf.Max(0, options.IndexOf(saved));
            string costume = options[outfit];
            string key = (mini ? "mini/" : "normal/") + costume;
            Loading = true;
            Stop();
            UmaContainerCharacter model;
            if (!_models.TryGetValue(key, out model))
            {
                var main = UmaViewerMain.Instance;
                var entry = main.Characters.FirstOrDefault(c => c.Id == Info.Id)
                    ?? new CharaEntry { Id = Info.Id, Name = Info.DisplayName };
                var preload = PetRuntime.BuildPreloadList(main, entry, mini, costume);
                // PreLoadAndRun 忙时会丢弃请求，等待释放再提交。回调只置位，不跨帧持有 Builder。
                float wait = Time.realtimeSinceStartup + 45;
                while (UmaAssetManager.LoadCoroutine != null)
                {
                    if (Time.realtimeSinceStartup > wait)
                    {
                        PetLog.Write("Preload queue timeout " + Info.Id);
                        Loading = false;
                        yield break;
                    }
                    yield return null;
                }
                bool ready = false;
                UmaAssetManager.PreLoadAndRun(preload, () => ready = true, _motion.Owner);
                float until = Time.realtimeSinceStartup + 45;
                while (!ready && Time.realtimeSinceStartup < until) yield return null;
                try
                {
                    if (!ready) throw new TimeoutException("preload");
                    UmaAssetManager.WithOwner(_motion.Owner, () => model = Assemble(entry, costume, mini));
                    _models.Add(key, model);
                }
                catch (Exception ex)
                {
                    PetLog.Write("Dual load failed " + Info.Id + ": " + ex);
                    Loading = false;
                    yield break;
                }
            }

            if (Model != null) Model.gameObject.SetActive(false);
            Model = model;
            _outfit = outfit;
            Model.gameObject.SetActive(Present && Visible);
            _motion.Bind(Model);
            _front = Model.transform.rotation;
            Camera.transform.position = new Vector3(0, mini ? _cfg.CameraMiniY : _cfg.CameraNormalY,
                mini ? _cfg.CameraMiniZ : _cfg.CameraNormalZ);
            Loading = false;
            _nextWalk = Time.time + UnityEngine.Random.Range(5f, 12f);
            PetLog.Write("Dual model " + Info.Id + " " + key + " instance=" + model.GetInstanceID());
        }

        private UmaContainerCharacter Assemble(CharaEntry entry, string costume, bool mini)
        {
            var builder = UmaViewerBuilder.Instance;
            var previous = builder.CurrentUMAContainer;
            var previousHead = builder.CurrentHead;
            var db = UmaDatabaseController.Instance;
            var faces = db.FaceTypeData;
            try
            {
                builder.CurrentUMAContainer = null;
                builder.CurrentHead = null;
                // FaceEmotionKeyTarget.Initialize 会把每一行的 target 和 morph 指向当前模型。
                if (!mini) db.FaceTypeData = faces.Select(f => new FaceTypeData {
                    label = f.label, eyebrow_l = f.eyebrow_l, eyebrow_r = f.eyebrow_r,
                    eye_l = f.eye_l, eye_r = f.eye_r, mouth = f.mouth, inverce_face_type = f.inverce_face_type,
                    mouth_shape_type = f.mouth_shape_type, set_face_group = f.set_face_group
                }).ToList();
                // 当前内核的 LoadUma 同步组装后直接 yield break。若将来变为异步，不允许跨帧切换全局状态。
                if (builder.LoadUma(entry, costume, mini).MoveNext())
                    throw new InvalidOperationException("Asynchronous LoadUma needs an instance API");
                var built = builder.CurrentUMAContainer;
                if (!built || !built.UmaAnimator || !built.OverrideController || built.Renderers.Count == 0)
                    throw new InvalidOperationException("Incomplete character");
                foreach (var renderer in built.Renderers)
                    if (renderer) renderer.gameObject.layer = _layer;
                built.UmaAnimator.applyRootMotion = false;
                built.UmaAnimator.keepAnimatorStateOnDisable = true;
                built.UmaAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                return built;
            }
            catch
            {
                if (builder.CurrentUMAContainer) UnityEngine.Object.Destroy(builder.CurrentUMAContainer.gameObject);
                throw;
            }
            finally
            {
                db.FaceTypeData = faces;
                builder.CurrentHead = previousHead;
                builder.CurrentUMAContainer = previous;
            }
        }

        public void SetPresent(bool value)
        {
            Stop();
            Present = value;
            Show(value);
        }

        public void Show(bool value)
        {
            bool shown = value && Present && Model;
            if (Model) Model.gameObject.SetActive(shown);
            if (shown) _activeUntil = Time.time + .5f;
            Camera.enabled = shown;
            Image.gameObject.SetActive(shown);
        }

        public void Place(Rect rect)
        {
            PetTheme.Place(Image.rectTransform, Vector2.zero, Vector2.zero, rect.size, rect.position);
        }

        public void MoveTo(Vector2 position, Vector2 desktop)
        {
            var display = PetDisplays.At(position + Size / 2);
            Position = display.Fit(new Rect(position, Size)).position;
        }

        private float _activeUntil;
        public void ScheduleRender(bool active, bool overloaded)
        {
            if (!Visible) return;
            int period = overloaded ? 3 : 2;
            bool idle = !active && !Moving && Time.time >= _activeUntil;
            int factor = overloaded && idle ? 1 : 2;
            bool resize = Camera.targetTexture.width != (int)Size.x * factor;
            if (resize) ResizeTarget(factor);
            Camera.enabled = resize || !idle || (Time.frameCount + _layer) % period == 0;
        }

        public void React(ChatReply reply)
        {
            if (Loading || !Model || !Present) return;
            Stop();
            _activeUntil = Time.time + 5;
            _motion.Play(reply);
        }

        public void Greet(bool clap)
        {
            Stop();
            _activeUntil = Time.time + 5;
            _motion.Play(new ChatReply {
                ActionAsset = "3d/motion/event/body/type00/anm_eve_type00_" + (clap ? "clap01_loop" : "hello02_01_loop"),
                ActionMiniAsset = "3d/motion/mini/event/body/type00/anm_min_eve_type00_" + (clap ? "clap01_loop" : "hello04_loop"),
                FaceAsset = "WaraiC", FaceMiniAsset = "WaraiC"
            });
        }

        public void Walk(Vector2 desktop, bool run)
        {
            if (Loading || !Model) return;
            var normal = run ? _cfg.WanderRunAssets : _cfg.WanderWalkAssets;
            var small = run ? _cfg.WanderRunMiniAssets : _cfg.WanderWalkMiniAssets;
            if (normal == null || normal.Length == 0 || small == null || small.Length == 0) return;
            var display = PetDisplays.At(Area.center).area;
            float dir = Area.center.x < display.center.x ? 1f : -1f;
            _target = Position + new Vector2(dir * UnityEngine.Random.Range(0.5f, 1f) * _cfg.WanderMaxDistance, 0);
            _target.x = Mathf.Clamp(_target.x, display.xMin, display.xMax - Size.x);
            _yaw = -dir * _cfg.WanderSideYaw * (_cfg.WanderYawInvert ? -1 : 1);
            _speed = Mathf.Max(20, run ? _cfg.WanderRunSpeed : _cfg.WanderWalkSpeed);
            int i = UnityEngine.Random.Range(0, Mathf.Min(normal.Length, small.Length));
            _motion.PlayHold(normal[i], small[i], Vector2.Distance(Position, _target) / _speed + 1);
            Moving = true;
        }

        public void Tick(Vector2 desktop, bool busy)
        {
            if (!Visible || Loading || busy) return;
            if (!Moving)
            {
                if (Wander && Time.time >= _nextWalk) Walk(desktop, UnityEngine.Random.value < _cfg.WanderRunChance);
                return;
            }
            Model.transform.rotation = Quaternion.Euler(0, _yaw, 0);
            Position = Vector2.MoveTowards(Position, _target, Time.deltaTime * _speed);
            if (Position == _target) Stop();
        }

        public void Stop()
        {
            _nextWalk = Time.time + UnityEngine.Random.Range(_cfg.WanderIntervalMin, _cfg.WanderIntervalMax);
            if (!Moving || !Model) return;
            Moving = false;
            Model.transform.rotation = _front;
            _motion.RestoreIdle();
        }

        public void Dispose()
        {
            Show(false);
            _motion.Bind(null);
            _motion.Owner.Dispose();
            UnityEngine.Object.Destroy(_motion);
            foreach (var model in _models.Values)
                if (model) UnityEngine.Object.Destroy(model.gameObject);
            _models.Clear();
            UnityEngine.Object.Destroy(Image.gameObject);
            var texture = Camera.targetTexture;
            Camera.targetTexture = null;
            texture.Release();
            UnityEngine.Object.Destroy(texture);
            UnityEngine.Object.Destroy(Camera.gameObject);
        }
    }
}
#endif
