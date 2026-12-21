#if PET_DUAL_P0 || UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace DesktopPet
{
    internal sealed partial class PetAgentDesktop
    {
        // 配合 scripts/probe_agents.py。只写临时历史，使用专用回环端口的假上游。
        public IEnumerator Probe()
        {
            var a = _slots[0];
            var b = _slots[1];
            float limit = Time.realtimeSinceStartup + 40;
            void Fail(string reason)
            {
                PetLog.Write("AGENT_FAIL " + reason + " " + a.Status + " " + b.Status);
                Application.Quit(1);
            }
            Transform InputArea(PetAgentSession member) =>
                member.UI.transform.Find("[DesktopPet]Canvas/ChatPanel/InputArea");
            InputField Draft(PetAgentSession member) => InputArea(member).Find("Input").GetComponent<InputField>();
            void Send(PetAgentSession member, string text)
            {
                Draft(member).text = text;
                InputArea(member).Find("Send").GetComponent<Button>().onClick.Invoke();
            }
            List<string> Rows(PetAgentSession member)
            {
                var rows = new List<string>();
                member.History.Load(item => rows.Add(item.text));
                return rows;
            }
            while ((!a.Ready || !b.Ready) && Time.realtimeSinceStartup < limit) yield return null;
            if (!a.Ready || !b.Ready) { Fail("connect"); yield break; }
            Open(a.Actor);
            yield return null;
            Send(a, "probe-slow-A");
            Draft(a).text = "draft-A";
            Open(b.Actor);
            yield return null;
            Send(b, "probe-fast-B");
            while (b.UI.IsWaitingReply && Time.realtimeSinceStartup < limit) yield return null;
            if (!a.UI.IsWaitingReply || Rows(b).Count != 2 || !b.UI.IsChatOpen)
            { Fail("interleave"); yield break; }
            while (a.UI.IsWaitingReply && Time.realtimeSinceStartup < limit) yield return null;
            if (a.Unread != 1 || !b.UI.IsChatOpen || Rows(a).Count != 2 ||
                !Rows(a).All(x => x.Contains("slow-A")) || !Rows(b).All(x => x.Contains("fast-B")))
            { Fail("history"); yield break; }
            Open(a.Actor);
            if (Draft(a).text != "draft-A" || a.Unread != 0) { Fail("draft"); yield break; }
            Settings(false);
            while (_busy && Time.realtimeSinceStartup < limit) yield return null;
            if (!_page || !_page.GetComponentInChildren<InputField>()) { Fail("memory"); yield break; }
            _page.GetComponentInChildren<InputField>().text = "probe-private";
            _page.GetComponentsInChildren<Button>().First().onClick.Invoke();
            while (_busy && Time.realtimeSinceStartup < limit) yield return null;
            Settings(true);
            while (_busy && Time.realtimeSinceStartup < limit) yield return null;
            if (_page.GetComponentsInChildren<InputField>().Length != 3) { Fail("persona"); yield break; }
            _page.GetComponentsInChildren<InputField>()[0].text = "probe-name";
            _page.GetComponentsInChildren<Button>().Last().onClick.Invoke();
            while (_busy && Time.realtimeSinceStartup < limit) yield return null;
            if (!a.UI.IsChatOpen) { Fail("save"); yield break; }
            Send(a, "probe-slow-cancel");
            yield return new WaitForSecondsRealtime(.25f);
            Remove(a.Actor);
            Restore(a.Actor);
            while (!a.Ready && Time.realtimeSinceStartup < limit) yield return null;
            if (!a.Ready) { Fail("rejoin"); yield break; }
            PetAgentSession.State mine = null, other = null;
            yield return a.Change("state", new PetAgentSession.Identity(), state => mine = state);
            yield return b.Change("state", new PetAgentSession.Identity(), state => other = state);
            if (mine?.private_count != 1 || other?.private_count != 0 ||
                mine.persona.name != "probe-name" || other.persona.name == "probe-name")
            { Fail("isolation"); yield break; }
            yield return new WaitForSecondsRealtime(2.5f);
            if (Rows(a).Count != 3 || a.Unread != 0) { Fail("late"); yield break; }
            PetLog.Write("AGENT_PASS same-character reversed-replies draft unread history memory persona remove restore");
            Application.Quit();
        }
    }
}
#endif
