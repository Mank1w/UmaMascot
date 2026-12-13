using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Mono.Data.Sqlite;
using UnityEngine;

namespace DesktopPet
{
    /// <summary>马娘分类：可育成 / 卫星；以权威名单的分组为准，card_data 仅用于交叉核对。</summary>
    public enum PetCharaKind
    {
        Playable,
        Satellite
    }

    /// <summary>一位可切换马娘的静态目录信息，全部由只读的 master.mdb 与资源索引推导。</summary>
    public sealed class PetCharaInfo
    {
        public int Id;
        public string JpName = string.Empty;
        /// <summary>名单指定的主流中文译名，所有展示均使用此值。</summary>
        public string CnName = string.Empty;
        /// <summary>名单中的其它译名，仅用于辅助查询，不参与任何展示。</summary>
        public string[] Aliases = new string[0];
        public PetCharaKind Kind;

        /// <summary>normal 体型下资源校验通过的专属服装 id（升序）。</summary>
        public List<string> Costumes = new List<string>();

        /// <summary>Q 版体型下资源校验通过的专属服装 id（升序）；为空表示该角色没有 Q 版模型。</summary>
        public List<string> MiniCostumes = new List<string>();

        /// <summary>服装 id → 显示名（优先取 dress_data 的名称）。</summary>
        public Dictionary<string, string> CostumeNames = new Dictionary<string, string>();

        public string DefaultCostumeId = "00";
        public string DefaultMiniCostumeId = string.Empty;

        public bool HasMini { get { return MiniCostumes.Count > 0; } }
        public string KindLabel { get { return Kind == PetCharaKind.Playable ? "可育成" : "卫星"; } }
        public string DisplayName { get { return string.IsNullOrEmpty(CnName) ? JpName : CnName; } }
        public string Subtitle
        {
            get { return string.IsNullOrEmpty(CnName) ? ("ID " + Id) : JpName; }
        }

        public bool HasCostume(string id) { return Costumes.Contains(id); }
        public bool HasMiniCostume(string id) { return MiniCostumes.Contains(id); }

        public string CostumeLabel(string id)
        {
            string name;
            if (CostumeNames.TryGetValue(id, out name) && !string.IsNullOrEmpty(name)) return name;
            return id == "00" ? "默认制服" : "服装 " + id;
        }

        /// <summary>
        /// 搜索匹配：主流译名、辅助译名别名、日文原名、角色 id 均可命中。
        /// 别名只在此处参与匹配，不会出现在目录行、标题或提示中。
        /// </summary>
        public bool Matches(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return true;
            string k = keyword.Trim();
            if (k.Length == 0) return true;
            if (Id.ToString().Contains(k)) return true;
            if (!string.IsNullOrEmpty(CnName) &&
                CnName.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(JpName) &&
                JpName.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (Aliases != null)
            {
                foreach (var a in Aliases)
                {
                    if (!string.IsNullOrEmpty(a) &&
                        a.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 切换模型功能的角色目录。
    ///
    /// 过滤口径（以 PetCharaNames 固化的权威名单为准，master.mdb 实测交叉核对）：
    ///   - 名单共 145 位，均以 chara_data.id ∈ [1000, 2000) 为键；不在名单内的一律排除；
    ///   - 其中 1139 カジノドライヴ（赌城大道／娱乐场）虽在该 id 段且无育成卡，
    ///     但按名单属 NPC 马娘，不进入目录；
    ///   - 分组由名单给出：136 位可育成、9 位卫星；card_data 的育成卡记录仅用于核对；
    ///   - id ≥ 2000（2001–2008 剧情角色、9001–9052 人类/传说 NPC）一律排除；
    ///   - mob_data / UmaViewerMain.MobCharacters（路人马娘）不在 chara_data 中，天然排除。
    ///
    /// 服装口径：只收「专属服装」目录 bdy{id}_{cid} / mbdy{id}_{cid}，且逐项校验
    /// builder 会以索引器强取的资源（cloth00、bust_cloth00、头模、Q 版头发）。
    /// 通用服装（bdy0xxx_*）与各角色的变体不混入，避免加载时 KeyNotFoundException。
    /// </summary>
    public static class PetCharaCatalog
    {
        public const int MinCharaId = 1000;
        public const int MaxCharaIdExclusive = 2000;

        private const string BodyPrefix = "3d/chara/body/";
        private const string MiniBodyPrefix = "3d/chara/mini/body/";
        private const string HeadPrefix = "3d/chara/head/";
        private const string MiniHeadPrefix = "3d/chara/mini/head/";

        /// <summary>
        /// 构建目录。dressName 为 (charaId, bodyTypeSub) → 服装名，可传 null（此时用 id 兜底）。
        /// </summary>
        public static List<PetCharaInfo> Build(UmaDatabaseController db,
            Dictionary<string, UmaDatabaseEntry> abList, Func<int, int, string> dressName)
        {
            var result = new List<PetCharaInfo>();
            if (db == null || db.CharaData == null || abList == null || abList.Count == 0) return result;

            var playable = LoadPlayableIds();
            var bodies = ScanExclusiveCostumes(abList);

            foreach (DataRow row in db.CharaData)
            {
                int id;
                try { id = Convert.ToInt32(row["id"]); }
                catch (Exception) { continue; }
                if (id < MinCharaId || id >= MaxCharaIdExclusive) continue;

                // 权威名单是收录范围的唯一判据：1139 等 NPC 马娘在此被排除。
                var preset = PetCharaNames.Get(id);
                if (preset == null) continue;

                string jp = row.Table.Columns.Contains("charaname")
                    ? Convert.ToString(row["charaname"]) : string.Empty;
                if (string.IsNullOrEmpty(jp)) jp = preset.Jp;
                var info = new PetCharaInfo
                {
                    Id = id,
                    JpName = jp ?? string.Empty,
                    CnName = preset.Cn,
                    Aliases = preset.Aliases,
                    Kind = preset.Kind
                };

                HashSet<string> normalIds, miniIds;
                bodies.Item1.TryGetValue(id, out normalIds);
                bodies.Item2.TryGetValue(id, out miniIds);

                if (normalIds != null)
                {
                    foreach (var cid in normalIds.OrderBy(s => s, StringComparer.Ordinal))
                    {
                        if (!IsNormalComplete(abList, id, cid)) continue;
                        info.Costumes.Add(cid);
                        info.CostumeNames[cid] = ResolveCostumeName(dressName, id, cid);
                    }
                }
                if (miniIds != null)
                {
                    foreach (var cid in miniIds.OrderBy(s => s, StringComparer.Ordinal))
                    {
                        if (!IsMiniComplete(abList, id, cid)) continue;
                        info.MiniCostumes.Add(cid);
                        if (!info.CostumeNames.ContainsKey(cid))
                            info.CostumeNames[cid] = ResolveCostumeName(dressName, id, cid);
                    }
                }

                // 没有可用 normal 服装的角色不进入目录，避免选中后必然加载失败。
                if (info.Costumes.Count == 0) continue;

                info.DefaultCostumeId = info.Costumes.Contains("00") ? "00" : info.Costumes[0];
                info.DefaultMiniCostumeId = info.MiniCostumes.Contains("00")
                    ? "00"
                    : (info.HasMini ? info.MiniCostumes[0] : string.Empty);
                result.Add(info);
            }

            VerifyKindConsistency(result, playable);
            return result.OrderBy(c => c.Id).ToList();
        }

        /// <summary>名单分组与 card_data 育成卡记录交叉核对，仅输出警告，不改变名单口径。</summary>
        private static void VerifyKindConsistency(List<PetCharaInfo> catalog, HashSet<int> playable)
        {
            if (playable == null || playable.Count == 0) return;
            var diff = catalog.Where(c =>
                (c.Kind == PetCharaKind.Playable) != playable.Contains(c.Id))
                .Select(c => c.Id.ToString()).ToArray();
            if (diff.Length > 0)
                Debug.LogWarning("[DesktopPet] 名单分组与 card_data 不一致的 id: " + string.Join(",", diff));
        }

        public static PetCharaInfo Find(List<PetCharaInfo> catalog, int id)
        {
            if (catalog == null) return null;
            return catalog.FirstOrDefault(c => c.Id == id);
        }

        /// <summary>从资源索引中扫出每位角色的专属服装 id；只认标准目录结构。</summary>
        private static Tuple<Dictionary<int, HashSet<string>>, Dictionary<int, HashSet<string>>>
            ScanExclusiveCostumes(Dictionary<string, UmaDatabaseEntry> abList)
        {
            var normal = new Dictionary<int, HashSet<string>>();
            var mini = new Dictionary<int, HashSet<string>>();

            foreach (var name in abList.Keys)
            {
                if (string.IsNullOrEmpty(name)) continue;
                // 先做前缀过滤，避免为 37 万条索引逐条 Split。
                if (!name.StartsWith(BodyPrefix + "bdy", StringComparison.Ordinal) &&
                    !name.StartsWith(MiniBodyPrefix + "mbdy", StringComparison.Ordinal)) continue;
                var seg = name.Split('/');
                string folder, file;
                bool isMini;

                // 3d/chara/body/bdy1001_00/pfb_bdy1001_00
                if (seg.Length == 5 && seg[0] == "3d" && seg[1] == "chara" && seg[2] == "body" &&
                    seg[3].StartsWith("bdy", StringComparison.Ordinal))
                {
                    folder = seg[3].Substring(3);
                    file = seg[4];
                    isMini = false;
                    if (file != "pfb_" + seg[3]) continue;
                }
                // 3d/chara/mini/body/mbdy1001_00/pfb_mbdy1001_00
                else if (seg.Length == 6 && seg[0] == "3d" && seg[1] == "chara" &&
                         seg[2] == "mini" && seg[3] == "body" &&
                         seg[4].StartsWith("mbdy", StringComparison.Ordinal))
                {
                    folder = seg[4].Substring(4);
                    file = seg[5];
                    isMini = true;
                    if (file != "pfb_" + seg[4]) continue;
                }
                else continue;

                var parts = folder.Split('_');
                if (parts.Length != 2) continue;
                int id;
                string cid = parts[1];
                if (!int.TryParse(parts[0], out id) || id < MinCharaId || id >= MaxCharaIdExclusive) continue;
                if (cid.Length == 0 || cid.Length > 2 || !cid.All(char.IsDigit)) continue;

                var table = isMini ? mini : normal;
                HashSet<string> set;
                if (!table.TryGetValue(id, out set))
                {
                    set = new HashSet<string>();
                    table[id] = set;
                }
                set.Add(cid);
            }

            return Tuple.Create(normal, mini);
        }

        private static bool IsNormalComplete(Dictionary<string, UmaDatabaseEntry> abList, int id, string cid)
        {
            string dir = BodyPrefix + $"bdy{id}_{cid}";
            if (!abList.ContainsKey(dir + $"/pfb_bdy{id}_{cid}")) return false;
            if (!abList.ContainsKey(dir + $"/clothes/pfb_bdy{id}_{cid}_cloth00")) return false;
            if (!abList.ContainsKey(dir + $"/clothes/pfb_bdy{id}_{cid}_bust_cloth00")) return false;

            // 头模：优先该服装的专属头，缺失时 builder 会回退到 _00。
            if (abList.ContainsKey(HeadPrefix + $"chr{id}_{cid}/pfb_chr{id}_{cid}")) return true;
            return abList.ContainsKey(HeadPrefix + $"chr{id}_00/pfb_chr{id}_00");
        }

        private static bool IsMiniComplete(Dictionary<string, UmaDatabaseEntry> abList, int id, string cid)
        {
            if (!abList.ContainsKey(MiniBodyPrefix + $"mbdy{id}_{cid}/pfb_mbdy{id}_{cid}")) return false;
            if (abList.ContainsKey(MiniHeadPrefix + $"mchr{id}_{cid}/pfb_mchr{id}_{cid}_hair")) return true;
            // 非 00 服装允许回退到 00 的 Q 版头发。
            return abList.ContainsKey(MiniHeadPrefix + $"mchr{id}_00/pfb_mchr{id}_00_hair");
        }

        private static string ResolveCostumeName(Func<int, int, string> dressName, int id, string cid)
        {
            int sub;
            if (dressName != null && int.TryParse(cid, out sub))
            {
                try
                {
                    var name = dressName(id, sub);
                    if (!string.IsNullOrEmpty(name)) return name;
                }
                catch (Exception) { }
            }
            return cid == "00" ? "默认制服" : "服装 " + cid;
        }

        /// <summary>只读查询 card_data，得到可育成马娘的 chara_id 集合。</summary>
        private static HashSet<int> LoadPlayableIds()
        {
            var ids = new HashSet<int>();
            string root = Config.Instance != null ? Config.Instance.MainPath : string.Empty;
            if (string.IsNullOrEmpty(root)) return ids;

            string[] files =
            {
                Path.Combine(root, "master", "master.mdb"),
                Path.Combine(root, "master", "master_umaviewer.mdb")
            };

            foreach (var file in files)
            {
                if (!File.Exists(file)) continue;
                if (TryReadCardIds(file, ids)) return ids;
            }
            Debug.LogWarning("[DesktopPet] card_data 读取失败，角色分类将全部按卫星马娘显示。");
            return ids;
        }

        private static bool TryReadCardIds(string file, HashSet<int> ids)
        {
            string[] connectionStrings =
            {
                $"Data Source={file};Read Only=True;",
                $"Data Source={file};"
            };

            foreach (var cs in connectionStrings)
            {
                try
                {
                    using (var conn = new SqliteConnection(cs))
                    {
                        conn.Open();
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.CommandText = "SELECT DISTINCT chara_id FROM card_data";
                            using (var reader = cmd.ExecuteReader())
                            {
                                while (reader.Read()) ids.Add(Convert.ToInt32(reader[0]));
                            }
                        }
                    }
                    return ids.Count > 0;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[DesktopPet] card_data 查询失败，尝试下一种连接方式: " + e.Message);
                }
            }
            return false;
        }

        /// <summary>诊断用：导出目录逐行摘要。</summary>
        public static List<string> DumpLines(List<PetCharaInfo> catalog)
        {
            var lines = new List<string>();
            if (catalog == null) return lines;
            lines.Add("TOTAL=" + catalog.Count);
            lines.Add("PLAYABLE=" + catalog.Count(c => c.Kind == PetCharaKind.Playable));
            lines.Add("SATELLITE=" + catalog.Count(c => c.Kind == PetCharaKind.Satellite));
            lines.Add("HAS_MINI=" + catalog.Count(c => c.HasMini));
            lines.Add("SOURCE=" + PetCharaNames.Source);
            lines.Add("ROSTER=" + PetCharaNames.Count);
            lines.Add("EXCLUDED_NPC_IN_RANGE=" + PetCharaNames.ExcludedNpcId + " カジノドライヴ");
            foreach (var c in catalog)
            {
                lines.Add($"CHARA id={c.Id} name={c.DisplayName} jp={c.JpName} kind={c.KindLabel} " +
                          $"aliases={string.Join(",", c.Aliases ?? new string[0])} " +
                          $"default={c.DefaultCostumeId} costumes={string.Join(",", c.Costumes.ToArray())} " +
                          $"mini={string.Join(",", c.MiniCostumes.ToArray())}");
            }
            return lines;
        }
    }
}
