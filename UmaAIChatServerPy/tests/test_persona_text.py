import unittest
from unittest.mock import Mock

from server.persona_library import PersonaLibrary
from server.prompt import PromptBuilder


class PersonaTextTests(unittest.TestCase):
    def test_role_only_and_single_common_prompt(self):
        library = PersonaLibrary()
        store, catalog = Mock(), Mock()
        catalog.enabled.return_value = []
        store.persona.return_value = {"name": "自定义名字", "user_title": "称呼"}
        builder = PromptBuilder(store, catalog, library)
        self.assertEqual(library.count, 145)
        for name in library.entries:
            body = builder.persona_text(name)
            self.assertTrue(body)
            self.assertNotIn(library.template.splitlines()[0], body)
            system = builder.system_prompt(name)
            self.assertEqual(system.count(library.common_text("自定义名字", "称呼")), 1)
            self.assertIn(body, system)
            self.assertNotIn("{profile}", system)

    def test_legacy_custom_profile(self):
        library = PersonaLibrary()
        legacy = library.template.replace("{profile}", "我的修改") + "\n\n例句"
        store = Mock()
        store.persona.return_value = {"text": legacy.replace("\n", "\r\n")}
        builder = PromptBuilder(store, Mock(), library)
        self.assertEqual(builder.persona_text(), "我的修改\n\n例句")
        edited = "自己的开头\n" + legacy
        self.assertEqual(library.character_text(edited), edited)
