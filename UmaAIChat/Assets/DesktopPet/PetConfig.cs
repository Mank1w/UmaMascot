using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>按角色记忆上次选择的服装，切换回该角色时自动恢复。</summary>
    [Serializable]
    public class PetCharaCostume
    {
        public int Id;
        public string CostumeId;
        public string MiniCostumeId;
    }

    /// <summary>
    /// 桌宠独立配置。配置文件位于工程根（构建后为 exe 同目录）的 pet_config.json，
    /// 不写入 Config.json，也不触碰游戏数据目录。
    /// </summary>
    [Serializable]
    public class PetConfigData
    {
        public bool StartInPetMode = true;
        public int CharaId = 1001;
        // P1 第二档案。0 自动选择另一位，也允许与 CharaId 相同。
        public int AgentSecondCharaId = 0;
        public string CharacterName = "特别周";
        public string CustomModelPath = "";
        public string TtsEndpoint = "";
        public string AsrEndpoint = "";
        public string TtsVoice = "";
        public string TtsLanguage = "1";

        public int PetWindowWidth = 160;
        public int PetWindowHeight = 200;
        // 原始宽高始终代表 100%，避免反复缩放累积舍入误差。
        public const int MinPetScale = 80;
        public const int MaxPetScale = 120;
        public int PetScalePercent = 100;

        public Vector2 PetSizeAt(int percent)
        {
            float scale = Mathf.Clamp(percent, MinPetScale, MaxPetScale) / 100f;
            return new Vector2(Mathf.Max(1, Mathf.RoundToInt(PetWindowWidth * scale)),
                               Mathf.Max(1, Mathf.RoundToInt(PetWindowHeight * scale)));
        }

        public Vector2 PetSize => PetSizeAt(PetScalePercent);

        /// <summary>UI 相对角色的方位偏好："Right" 表示优先让 UI 出现在角色右侧；空间不足时自动反向。</summary>
        public string PetExpandedSide = "Right";

        /// <summary>保留字段，兼容旧配置；扩窗尺寸现按覆盖层类型实时计算。</summary>
        public int PetExpandedWidth = 900;
        public int PetExpandedHeight = 620;

        /// <summary>角色与侧边 UI 的间距、窗口留白（像素）。</summary>
        public int PetOverlayGap = 16;
        public int PetOverlayMarginX = 24;
        public int PetOverlayMarginY = 24;

        /// <summary>三种覆盖层各自的尺寸。窗口 = 角色区 + 间距 + 对应 UI + 留白，不再共用一套大窗口。</summary>
        public int MenuOverlayWidth = 220;
        /// <summary>右键菜单最小高度；实际高度不小于当前菜单内容。</summary>
        public int MenuOverlayHeight = 384;
        public int BubbleOverlayWidth = 560;
        public int BubbleOverlayHeight = 150;
        public int ChatOverlayWidth = 620;
        public int ChatOverlayHeight = 560;

        public int ViewerWindowWidth = 1280;
        public int ViewerWindowHeight = 800;
        /// <summary>查看器参考分辨率与锁定宽高比（W/H）；UI 按该尺寸等比缩放。</summary>
        public int ViewerReferenceWidth = 1280;
        public int ViewerReferenceHeight = 800;
        /// <summary>查看器显示形态：false=固定 1280×800 窗口，true=全屏。</summary>
        public bool ViewerFullscreen = false;
        public int WindowX = -1;
        public int WindowY = -1;
        public bool Topmost = true;

        /// <summary>透明方式："ColorKey" 由系统按纯黑抠色（URP 下最稳）；"Alpha" 依赖 framebuffer alpha。</summary>
        public string TransparentMode = "ColorKey";

        /// <summary>若实机拖拽的上下方向与鼠标相反，改为 true（无需重建，重启 exe 生效）。</summary>
        public bool DragInvertY = false;

        public float BubbleDelaySeconds = 2.5f;
        public float BubbleMinSeconds = 5f;
        public float BubbleMaxSeconds = 15f;
        public float BubbleIntervalMin = 45f;
        public float BubbleIntervalMax = 90f;

        // 相机可见 y 范围 = camY ± z*tan(FOV/2)。FOV40 时 tan20≈0.364：
        // mini 0.55±1.7*0.364 = [-0.069, 1.169]；normal 0.70±2.6*0.364 = [-0.246, 1.646]，
        // 脚 y=0 完整可见且脚部屏幕位置约 100px，给底部服装条留出空间。
        public float CameraMiniY = 0.55f;
        public float CameraMiniZ = 1.7f;
        public float CameraNormalY = 0.70f;
        public float CameraNormalZ = 2.6f;
        /// <summary>查看器模式下相机的水平偏移（正值使角色出现在画面右侧，避开左侧对话面板）。</summary>
        public float ViewerCameraX = 0.6f;
        public float CameraFov = 40f;

        /// <summary>
        /// 查看器滚轮缩放区间与速度。最远（模型最小）时保证全身完整；
        /// 拉近（放大）时镜头逐渐抬向脸部，脚被裁出画面属于预期。
        /// </summary>
        public float ViewerZoomMin = 1.8f;
        public float ViewerZoomMax = 3.4f;
        public float ViewerZoomSpeed = 0.22f;

        /// <summary>放大到最近端时相机对准的脸部高度（世界 y）。</summary>
        public float ViewerFaceY = 1.15f;

        /// <summary>查看器左键水平拖动旋转模型的灵敏度（度 / Mouse X 单位）。</summary>
        public float ViewerYawSpeed = 6f;

        /// <summary>默认方向为「鼠标往左拖，模型正面跟着往左转」；若实机仍相反，改为 true。</summary>
        public bool ViewerYawInvert = false;

        /// <summary>
        /// 切换模型面板中鼠标滚轮每格滚动的像素数。列表行高 54px，默认 54 表示一格约一行；
        /// 调大更快（108 约两行/格），调小更慢（27 约半行/格）。
        /// 改 exe 同目录 pet_config.json 后重启生效，无需重建。
        /// </summary>
        public float CharaScrollSensitivity = 54f;
        /// <summary>设置子页面滚轮每格位移；内容约 3500px，取值过小会显得迟钝。</summary>
        public float SettingsScrollSensitivity = 120f;

        /// <summary>点击模型播放互动动作的时长与动作关键字。</summary>
        public float ClickActionSeconds = 4.5f;
        public string[] ClickActionKeywords = { "hello", "clap", "happy", "laugh", "good" };

        /// <summary>当前服装 id，查看器与桌宠 mini 共用；重启后保留。</summary>
        public string CurrentCostumeId = "00";

        /// <summary>每位角色上次使用的服装；切换角色时不会沿用上一位角色的服装 id。</summary>
        public List<PetCharaCostume> CharaCostumes = new List<PetCharaCostume>();

        /// <summary>normal / Q 版分别记忆，桌宠切换不会覆盖查看器里选的服装。</summary>
        public string GetCharaCostume(int id, bool mini)
        {
            if (CharaCostumes == null) return string.Empty;
            foreach (var e in CharaCostumes)
            {
                if (e == null || e.Id != id) continue;
                return mini ? (e.MiniCostumeId ?? string.Empty) : (e.CostumeId ?? string.Empty);
            }
            return string.Empty;
        }

        public string GetCharaCostume(int id) { return GetCharaCostume(id, false); }

        public void SetCharaCostume(int id, string costumeId, bool mini)
        {
            if (CharaCostumes == null) CharaCostumes = new List<PetCharaCostume>();
            foreach (var e in CharaCostumes)
            {
                if (e != null && e.Id == id)
                {
                    if (mini) e.MiniCostumeId = costumeId;
                    else e.CostumeId = costumeId;
                    return;
                }
            }
            CharaCostumes.Add(new PetCharaCostume
            {
                Id = id,
                CostumeId = mini ? string.Empty : costumeId,
                MiniCostumeId = mini ? costumeId : string.Empty
            });
        }

        /// <summary>远程对话端点与超时。EnableRemoteChat=false 时回到本地桩。</summary>
        public string ChatEndpoint = "http://127.0.0.1:32679/v1/chat";
        public bool EnableRemoteChat = true;
        public float ChatTimeoutSeconds = 75f;
        public string ChatEmotionCsv = "思考,打招呼,一般对话,鼓励";

        /// <summary>动作与表情持续时间：动作结束回 idle，表情结束复位。</summary>
        public float PerformanceActionSeconds = 4f;
        public float PerformanceFaceSeconds = 8f;

        /// <summary>
        /// 桌宠自主走动：每隔 WanderIntervalMin~Max 秒播放一段行走 / 跑步循环动作，
        /// 并让透明窗口在屏幕内平移；WanderMoveWindow=false 时只播动作、不移动窗口。
        /// 聊天面板 / 菜单 / 主动气泡展开、用户拖拽、模型加载期间自动让位。
        /// 动作键来自 3d/motion/event/body/type00 与 Q 版对应目录，已在资源转储中核对。
        /// </summary>
        public bool WanderEnabled = true;
        public bool WanderMoveWindow = true;
        public float WanderIntervalMin = 20f;
        public float WanderIntervalMax = 45f;
        public float WanderRunChance = 0.35f;
        public float WanderWalkSpeed = 55f;
        public float WanderRunSpeed = 130f;
        public float WanderMaxDistance = 360f;
        public int WanderScreenMargin = 24;

        /// <summary>
        /// 走动 / 跑动时模型转到的侧面角度（度）：90 为纯侧面，0 为保持正面。
        /// 方向自动跟随窗口移动方向：向右走脸朝屏幕右（yaw=-angle），向左走脸朝屏幕左（yaw=+angle）。
        /// 走动结束或被打断时恢复原来的正面朝向。
        /// </summary>
        public float WanderSideYaw = 90f;
        /// <summary>实机若发现侧面朝向与移动方向相反，改为 true 翻转。</summary>
        public bool WanderYawInvert = false;

        public string[] WanderWalkAssets =
        {
            "3d/motion/event/body/type00/anm_eve_type00_walk01_loop",
            "3d/motion/event/body/type00/anm_eve_type00_walk02_loop",
            "3d/motion/event/body/type00/anm_eve_type00_walk03_loop"
        };

        public string[] WanderWalkMiniAssets =
        {
            "3d/motion/mini/event/body/type00/anm_min_eve_type00_walk01_loop",
            "3d/motion/mini/event/body/type00/anm_min_eve_type00_walk02_loop",
            "3d/motion/mini/event/body/type00/anm_min_eve_type00_walk01_loop"
        };

        public string[] WanderRunAssets =
        {
            "3d/motion/event/body/type00/anm_eve_type00_run01_loop",
            "3d/motion/event/body/type00/anm_eve_type00_run02_loop"
        };

        public string[] WanderRunMiniAssets =
        {
            "3d/motion/mini/event/body/type00/anm_min_eve_type00_run00_loop",
            "3d/motion/mini/event/body/type00/anm_min_eve_type00_run02_loop"
        };

        /// <summary>屏幕感知默认关闭；右键菜单开关与设置页共用此状态。</summary>
        public bool PerceptionEnabled = false;

        /// <summary>
        /// 开机自启动镜像。状态权威是 HKCU\...\Run 下的 "UmaDesktopPet" 项，
        /// 启动时由 PetAutoStart.IsEnabled() 回写；菜单以注册表为准显示蹄铁状态。
        /// </summary>
        public bool AutoStartEnabled = false;

        /// <summary>
        /// 服务端进程托管。ServerExecutable 为空时按发布期形态 exe 同目录 server\server.exe 处理；
        /// 开发期可填 conda backend 解释器与参数，均不硬编码进代码。
        /// </summary>
        public string ServerExecutable = "";
        public string ServerArgs = "";
        public string ServerWorkDir = "";

        public string[] ProactiveLines =
        {
            "今天也一起加油吧！",
            "训练辛苦了，要不要休息一下？",
            "咦，你在看什么呢？",
            "我一直在这里陪着你哦。",
            "外面天气好像不错呢。"
        };

        public string[] StubReplies =
        {
            "（界面演示）收到啦，等接上模型就能好好回你～",
            "（界面演示）这句话我先记下了。",
            "（界面演示）嗯嗯，我在听！",
            "（界面演示）对话接口已经预留好啦。"
        };

        public string[] ViewerEntryNames = { "切换模型", "设置" };
    }

    public static class PetConfig
    {
        private static string FilePath
        {
            get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "pet_config.json")); }
        }

        public static PetConfigData Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var data = JsonUtility.FromJson<PetConfigData>(File.ReadAllText(FilePath));
                    if (data != null)
                    {
                        // 旧版 JsonUtility 反序列化缺失的整数字段时可能返回 0。
                        data.PetScalePercent = data.PetScalePercent == 0 ? 100 :
                            Mathf.Clamp(data.PetScalePercent, PetConfigData.MinPetScale, PetConfigData.MaxPetScale);
                        return data;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DesktopPet] 配置读取失败，改用默认值: " + e.Message);
            }

            var fallback = new PetConfigData();
            Save(fallback);
            return fallback;
        }

        public static bool Save(PetConfigData data)
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(data, true), System.Text.Encoding.UTF8);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DesktopPet] 配置写入失败: " + e.Message);
                return false;
            }
        }
    }
}
