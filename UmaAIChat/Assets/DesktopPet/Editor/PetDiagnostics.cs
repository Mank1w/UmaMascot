#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using DesktopPet;

namespace DesktopPet.Editor
{
    /// <summary>
    /// 只读资源盘点：导出指定角色的 normal / mini 服装前缀、可用互动动作名与角色数据表字段。
    /// 菜单 DesktopPet/Dump Character Assets，或 -executeMethod DesktopPet.Editor.PetDiagnostics.DumpCharacterAssets。
    /// </summary>
    public static class PetDiagnostics
    {
        private const int CharaId = 1001;

        [MenuItem("DesktopPet/Dump Character Assets")]
        public static void DumpCharacterAssets()
        {
            var lines = new List<string>();
            try
            {
                new Config();
                var db = UmaDatabaseController.Instance;
                var entries = db.MetaEntries;
                lines.Add("META_COUNT=" + (entries != null ? entries.Count : 0));

                if (entries != null)
                {
                    DumpPrefix(lines, entries, "NORMAL_BODY", $"3d/chara/body/bdy{CharaId}_", 300);
                    DumpPrefix(lines, entries, "MINI_BODY", $"3d/chara/mini/body/mbdy{CharaId}_", 300);
                    DumpPrefix(lines, entries, "NORMAL_GENERIC", "3d/chara/body/bdy0", 160);
                    DumpPrefix(lines, entries, "MINI_GENERIC", "3d/chara/mini/body/mbdy0", 160);
                    DumpMotions(lines, entries);
                }

                var row = db.CharaData.FirstOrDefault(r => Convert.ToInt32(r["id"]) == CharaId);
                if (row != null)
                {
                    foreach (System.Data.DataColumn c in row.Table.Columns)
                        lines.Add("CHARA_COL " + c.ColumnName + "=" + row[c]);
                }

                var dress = db.DressData
                    .Where(r => r.Table.Columns.Contains("chara_id") && Convert.ToInt32(r["chara_id"]) == CharaId)
                    .ToList();
                lines.Add("DRESS_COUNT_1001=" + dress.Count);
                foreach (var d in dress)
                {
                    lines.Add("DRESS id=" + Safe(d, "id") + " body_type=" + Safe(d, "body_type") +
                              " body_type_sub=" + Safe(d, "body_type_sub") +
                              " have_mini=" + Safe(d, "have_mini") +
                              " general_purpose=" + Safe(d, "general_purpose"));
                }
            }
            catch (Exception e)
            {
                lines.Add("ERROR " + e);
            }

            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "UmaViewer_docs", "verification", "pet_assets_dump.txt"));
            File.WriteAllLines(path, lines.ToArray(), System.Text.Encoding.UTF8);
            Debug.Log("[DesktopPet] Dump written: " + path + " lines=" + lines.Count);
        }

        /// <summary>
        /// 导出「切换模型」运行时目录，用于核对分类口径与每位马娘的可用服装。
        /// 菜单 DesktopPet/Dump Chara Catalog，或 -executeMethod DesktopPet.Editor.PetDiagnostics.DumpCharaCatalog。
        /// </summary>
        [MenuItem("DesktopPet/Dump Chara Catalog")]
        public static void DumpCharaCatalog()
        {
            var lines = new List<string>();
            try
            {
                new Config();
                var db = UmaDatabaseController.Instance;
                var catalog = PetCharaCatalog.Build(db, db.MetaEntries, null);
                lines.AddRange(PetCharaCatalog.DumpLines(catalog));
                lines.Add("EXCLUDED_NPC=" + db.CharaData.Count(r => Convert.ToInt32(r["id"]) >= 2000));
                lines.Add("EXCLUDED_MOB=" + (db.MobCharaData != null ? db.MobCharaData.Count : 0));
            }
            catch (Exception e)
            {
                lines.Add("ERROR " + e);
            }

            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "UmaViewer_docs", "verification", "chara_catalog_dump.txt"));
            File.WriteAllLines(path, lines.ToArray(), System.Text.Encoding.UTF8);
            Debug.Log("[DesktopPet] Chara catalog written: " + path + " lines=" + lines.Count);
        }

        /// <summary>
        /// 只读导出动作与表情目录候选：normal/mini 通用循环动作、face_type_data 与 mini_face_type_data。
        /// 菜单 DesktopPet/Dump Performance Catalog，或 -executeMethod DesktopPet.Editor.PetDiagnostics.DumpPerformanceCatalog。
        /// </summary>
        [MenuItem("DesktopPet/Dump Performance Catalog")]
        public static void DumpPerformanceCatalog()
        {
            var lines = new List<string>();
            try
            {
                new Config();
                var db = UmaDatabaseController.Instance;
                var names = db.MetaEntries.Values
                    .Where(e => e != null && e.Name != null && e.Name.StartsWith("3d/motion/"))
                    .Select(e => e.Name).Distinct().OrderBy(x => x).ToList();
                lines.Add("MOTION_TOTAL=" + names.Count);
                foreach (var tag in new[] { "NORMAL_TYPE00", "MINI_TYPE00", "MINI_CHARA1001" })
                {
                    string prefix = tag == "NORMAL_TYPE00" ? "3d/motion/event/body/type00/"
                        : tag == "MINI_TYPE00" ? "3d/motion/mini/event/body/type00/"
                        : "3d/motion/mini/event/body/chara/chr1001_00/";
                    var hits = names.Where(n => n.StartsWith(prefix) && !n.EndsWith("_mirror")).ToList();
                    lines.Add(tag + "_COUNT=" + hits.Count);
                    foreach (var n in hits) lines.Add(tag + " " + n);
                }
                foreach (var r in db.FaceTypeData)
                    lines.Add("FACE " + r.label + " mouth_shape_type=" + r.mouth_shape_type +
                              " set_face_group=" + r.set_face_group);
                // mini 表情索引不在托管结构里，直接读表以核对 UV 偏移。
                var conn = new Mono.Data.Sqlite.SqliteConnection(
                    $@"Data Source={Config.Instance.MainPath}/master/master.mdb;");
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT * FROM mini_face_type_data";
                    using (var rd = cmd.ExecuteReader())
                        while (rd.Read())
                            lines.Add("MINI_FACE " + string.Join(",", Enumerable.Range(0, rd.FieldCount)
                                .Select(i => rd.GetValue(i).ToString()).ToArray()));
                }
                conn.Close();
                conn.Dispose();
            }
            catch (Exception e)
            {
                lines.Add("ERROR " + e);
            }
            var path = Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "UmaViewer_docs", "verification", "performance_catalog_dump.txt"));
            File.WriteAllLines(path, lines.ToArray(), System.Text.Encoding.UTF8);
            Debug.Log("[DesktopPet] Performance catalog written: " + path + " lines=" + lines.Count);
        }

        private static string Safe(System.Data.DataRow row, string column)
        {
            return row.Table.Columns.Contains(column) ? Convert.ToString(row[column]) : "?";
        }

        private static void DumpPrefix(List<string> lines, Dictionary<string, UmaDatabaseEntry> entries,
            string tag, string prefix, int max)
        {
            var list = entries.Values
                .Where(e => e != null && e.Name != null && e.Name.StartsWith(prefix))
                .Select(e => e.Name).OrderBy(x => x).Take(max).ToList();
            lines.Add(tag + "_COUNT=" + list.Count);
            foreach (var n in list) lines.Add(tag + " " + n);
        }

        private static void DumpMotions(List<string> lines, Dictionary<string, UmaDatabaseEntry> entries)
        {
            var all = entries.Values
                .Where(e => e != null && e.Name != null && e.Name.StartsWith("3d/motion/"))
                .Select(e => e.Name).ToList();
            lines.Add("MOTION_TOTAL=" + all.Count);

            string[] keys =
            {
                "hello", "clap", "happy", "laugh", "touch", "pose",
                "good", "think", "idle01", "nade", "fureai", "reaction"
            };
            foreach (var k in keys)
            {
                var hits = all.Where(n => n.Contains(k)).Take(60).ToList();
                lines.Add("MOTION_KEY " + k + " count=" + hits.Count);
                foreach (var n in hits) lines.Add("MOTION " + n);
            }

            var chr = all.Where(n => n.Contains("chr1001")).Take(100).ToList();
            lines.Add("MOTION_CHR1001=" + chr.Count);
            foreach (var n in chr) lines.Add("MOTION_CHR " + n);
        }
    }
}
#endif
