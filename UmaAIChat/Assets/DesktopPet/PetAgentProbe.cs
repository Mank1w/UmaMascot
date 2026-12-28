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
            yield return ((PetDualPrototype)_host).ProbeMembers();
        }
    }
    internal sealed partial class PetDualPrototype
    {
        internal IEnumerator ProbeMembers()
        {
            Members();
            _search.text = "1002";
            yield return null;
            var add = _rows.GetComponentsInChildren<Button>().FirstOrDefault();
            if (!add || !PetDualRegion.Hits(_membersRect.center)) { Fail("member panel"); yield break; }
            add.onClick.Invoke();
            float limit = Time.realtimeSinceStartup + 50;
            while (_changing && Time.realtimeSinceStartup < limit) yield return null;
            var a = _actors[0];
            var b = _actors[1];
            var c = _actors[2];
            if (c == null || c.Info.Id != 1002) { Fail("join third"); yield break; }
            var m = _book.live[2];
            while (!_agents.For(c).Ready && Time.realtimeSinceStartup < limit) yield return null;
            if (!_agents.For(c).Ready || !VisiblePixels(c)) { Fail("third active"); yield break; }
            CloseMembers();
            a.MoveTo(new Vector2(70, 60), _work.size);
            b.MoveTo(new Vector2(70 + a.Size.x, 60), _work.size);
            c.MoveTo(new Vector2(70 + 2.1f * a.Size.x, 60), _work.size);
            _book.social = true;
            yield return new WaitForSecondsRealtime(1.7f);
            if (!InMeeting(a) || !InMeeting(b) || InMeeting(c) || !_bubbles[0].gameObject.activeSelf ||
                !_bubbles[0].GetComponentInChildren<Text>().text.Contains("echo"))
            { Fail("social first turn"); yield break; }
            float until = Time.realtimeSinceStartup + 8;
            while (!_bubbles[1].gameObject.activeSelf && Time.realtimeSinceStartup < until) yield return null;
            if (!_bubbles[1].gameObject.activeSelf) { Fail("social second turn"); yield break; }
            Pointer(EventType.MouseDown, 0, a.Area.center);
            Pointer(EventType.MouseDrag, 0, a.Area.center + Vector2.up * 250);
            Pointer(EventType.MouseUp, 0, a.Area.center);
            if (_meeting != null || _bubbles[1].gameObject.activeSelf) { Fail("drag interrupt"); yield break; }
            yield return new WaitForSecondsRealtime(1.8f);
            if (!InMeeting(b) || !InMeeting(c)) { Fail("second pair"); yield break; }
            _agents.Open(c);
            if (_meeting != null || !_agents.Focused(c)) { Fail("chat interrupt"); yield break; }
            _agents.Close();
            yield return new WaitForSecondsRealtime(1.5f);
            if (_meeting != null) { Fail("repeat"); yield break; }
            _book.social = false;
            var pos = c.Position;
            var old = _agents.For(c).Address;
            Archive(c);
            yield return new WaitForSecondsRealtime(.5f);
            yield return Join(m);
            c = _actors[2];
            if (c == null || c.Position != pos || _agents.For(c).Address.agent_id != old.agent_id ||
                _agents.For(c).Address.instance_id == old.instance_id)
            { Fail("restore position and identity"); yield break; }
            until = Time.realtimeSinceStartup + 15;
            while (!_agents.For(c).Ready && Time.realtimeSinceStartup < until) yield return null;
            if (!_agents.For(c).Ready) { Fail("reopen third"); yield break; }
            Archive(c);
            yield return Erase(m);
            if (_book.records.Contains(m)) { Fail("erase"); yield break; }
            for (int i = 2; i < PetRoster.Capacity; i++)
            {
                yield return Join(_book.New(1001 + i, false, FreePlace() + _work.position));
                if (_actors[i] == null) { Fail("add slot " + i); yield break; }
            }
            yield return new WaitForSecondsRealtime(.6f);
            var saved = _book.Reload();
            for (int i = 0; i < PetRoster.Capacity; i++)
            {
                var actor = _actors[i];
                var snapshot = saved.records.Find(r => r.id == _book.live[i].id);
                if (snapshot == null || !snapshot.active || snapshot.position != actor.Position + _work.position ||
                    snapshot.costume != actor.Costume || !_agents.For(actor).Ready || !VisiblePixels(actor))
                { Fail("six cameras or saved roster " + i); yield break; }
            }
            for (int i = 2; i < PetRoster.Capacity; i++) Archive(_actors[i]);
            Archive(b);
            Archive(a);
            yield return null;
            if (!_members || !PetDualRegion.Hits(_membersRect.center)) { Fail("zero members"); yield break; }
            PetLog.Write("P2_PASS search third camera pair turns drag chat cooldown restore erase six cameras saved-roster empty");
            Application.Quit();
        }
    }
}
#endif
