using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class RuntimeUISkillsTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [TearDown]
        public void TearDown()
        {
            GameObjectFinder.InvalidateCache();
        }

        [Test]
        public void InteractUI_Click_Button_InvokesOnClick()
        {
            CreateCanvas();
            var buttonGo = CreateButton("PlayButton");
            var clicked = false;
            buttonGo.GetComponent<Button>().onClick.AddListener(() => clicked = true);

            GameObjectFinder.InvalidateCache();

            var result = RuntimeUISkills.InteractUI(name: "PlayButton", action: "click");

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.AreEqual("ugui", GetProperty<string>(result, "system"));
            Assert.IsTrue(clicked);
        }

        [Test]
        public void InteractUI_SetValue_Toggle_UpdatesValue()
        {
            CreateCanvas();
            var toggleGo = new GameObject("MusicToggle", typeof(RectTransform), typeof(Image), typeof(Toggle));
            toggleGo.transform.SetParent(GameObject.Find("Canvas").transform, false);
            var toggle = toggleGo.GetComponent<Toggle>();
            toggle.isOn = false;

            GameObjectFinder.InvalidateCache();

            var result = RuntimeUISkills.InteractUI(name: "MusicToggle", action: "set_value", value: "true");

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.IsTrue(toggle.isOn);
            Assert.IsTrue(GetProperty<bool>(result, "interactable"));
        }

        [Test]
        public void UIGetElementState_Button_ReturnsExpectedMetadata()
        {
            CreateCanvas();
            CreateButton("InspectButton");

            GameObjectFinder.InvalidateCache();

            var result = RuntimeUISkills.UIGetElementState(name: "InspectButton");

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.IsTrue(GetProperty<bool>(result, "exists"));
            Assert.IsTrue(GetProperty<bool>(result, "visible"));
            Assert.IsTrue(GetProperty<bool>(result, "enabled"));
            Assert.IsTrue(GetProperty<bool>(result, "interactable"));
            Assert.AreEqual("Button", GetProperty<string>(result, "elementType"));
            Assert.AreEqual("InspectButton", GetProperty<string>(result, "name"));
            Assert.AreEqual("Canvas/InspectButton", GetProperty<string>(result, "path"));
        }

        [Test]
        public void UIWaitForElement_ImmediateMatch_ReturnsCompleted()
        {
            CreateCanvas();
            CreateButton("WaitButton");

            GameObjectFinder.InvalidateCache();

            var result = RuntimeUISkills.UIWaitForElement(name: "WaitButton", condition: "exists", timeoutSeconds: 1f, pollIntervalMs: 50);

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.AreEqual("completed", GetProperty<string>(result, "status"));
            Assert.IsTrue(GetProperty<bool>(result, "matched"));
            Assert.IsTrue(GetProperty<bool>(result, "exists"));
        }

        [Test]
        public void UIGetElementState_NotFound_ReturnsExistsFalse()
        {
            var result = RuntimeUISkills.UIGetElementState(name: "MissingButton");

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.AreEqual("ugui", GetProperty<string>(result, "system"));
            Assert.IsFalse(GetProperty<bool>(result, "exists"));
        }

        private static GameObject CreateCanvas()
        {
            var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            return canvasGo;
        }

        private static GameObject CreateButton(string name)
        {
            var buttonGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            buttonGo.transform.SetParent(GameObject.Find("Canvas").transform, false);

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(buttonGo.transform, false);
            textGo.GetComponent<Text>().text = "Label";

            return buttonGo;
        }

        private static T GetProperty<T>(object target, string name)
        {
            var property = target.GetType().GetProperty(name);
            Assert.IsNotNull(property, $"Property '{name}' not found.");
            return (T)property.GetValue(target);
        }
    }
}
