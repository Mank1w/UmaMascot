from fastapi.testclient import TestClient

from server.app import create_app
from server.config import ConfigStore
from server.perception.trigger import PendingProactive, PerceptionLoop


def test_disabled_perception_discards_pending_and_late_replies(tmp_path):
    store = ConfigStore(tmp_path / "server.toml")
    pending = PendingProactive()
    loop = PerceptionLoop(store, None, pending)
    # 不启动 lifespan，测试不采集真实屏幕、不连接模型。
    client = TestClient(create_app(store, None, None, loop, pending, None, None))
    path = "/v1/proactive/pull"
    client.post("/v1/perception", json={"enabled": True}).raise_for_status()
    pending.push({"Message": "first"})
    assert client.get(path).json() == {"Message": "first"}
    pending.push({"Message": "queued"})
    client.post("/v1/perception", json={"enabled": False}).raise_for_status()
    assert pending.item is None
    pending.push({"Message": "late"})
    assert client.get(path).json() == {}
    client.post("/v1/perception", json={"enabled": True}).raise_for_status()
    assert client.get(path).json() == {}
