using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class InputAutomationSkillsTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
            CreateEventSystem();
        }

        [TearDown]
        public void TearDown()
        {
            GameObjectFinder.InvalidateCache();
        }

        [Test]
        public void PointerDown_And_Up_InvokeUGuiPointerHandlers()
        {
            CreateCanvas();
            var target = new GameObject("PointerTarget", typeof(RectTransform), typeof(Image), typeof(PointerProbe));
            target.transform.SetParent(GameObject.Find("Canvas").transform, false);

            GameObjectFinder.InvalidateCache();

            var down = InputAutomationSkills.PointerDown(name: "PointerTarget", pointerId: 3, x: 10f, y: 20f);
            var up = InputAutomationSkills.PointerUp(pointerId: 3, x: 10f, y: 20f);
            var probe = target.GetComponent<PointerProbe>();

            Assert.IsTrue(GetProperty<bool>(down, "success"));
            Assert.IsTrue(GetProperty<bool>(up, "success"));
            Assert.AreEqual(1, probe.PointerDownCount);
            Assert.AreEqual(1, probe.PointerUpCount);
            Assert.AreEqual(1, probe.PointerClickCount);
        }

        [Test]
        public void Drag_InvokesUGuiDragHandlers()
        {
            CreateCanvas();
            var target = new GameObject("DragTarget", typeof(RectTransform), typeof(Image), typeof(DragProbe));
            target.transform.SetParent(GameObject.Find("Canvas").transform, false);

            GameObjectFinder.InvalidateCache();

            var result = InputAutomationSkills.Drag(name: "DragTarget", pointerId: 5, startX: 0f, startY: 0f, endX: 50f, endY: 25f);
            var probe = target.GetComponent<DragProbe>();

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.AreEqual(1, probe.BeginDragCount);
            Assert.AreEqual(1, probe.DragCount);
            Assert.AreEqual(1, probe.EndDragCount);
        }

        [Test]
        public void PointerUp_WithoutSession_ReturnsError()
        {
            CreateCanvas();
            CreateButton("LoosePointerTarget");

            GameObjectFinder.InvalidateCache();

            var result = InputAutomationSkills.PointerUp(pointerId: 99, name: "LoosePointerTarget");
            var error = result.GetType().GetProperty("error");

            Assert.IsNotNull(error);
            StringAssert.Contains("Pointer session not found", error.GetValue(result)?.ToString());
        }

        [Test]
        public void TapKey_OnInputField_AppendsAndDeletesText()
        {
            CreateCanvas();
            CreateInputField("PlayerName");

            GameObjectFinder.InvalidateCache();

            var append = InputAutomationSkills.TapKey(name: "PlayerName", key: "A");
            var backspace = InputAutomationSkills.TapKey(name: "PlayerName", key: "Backspace");
            var input = GameObject.Find("PlayerName").GetComponent<InputField>();

            Assert.IsTrue(GetProperty<bool>(append, "success"));
            Assert.IsTrue(GetProperty<bool>(backspace, "success"));
            Assert.AreEqual(string.Empty, input.text);
        }

        [Test]
        public void TapKey_OnButton_ReturnInvokesOnClick()
        {
            CreateCanvas();
            var buttonGo = CreateButton("SubmitButton");
            var clicked = false;
            buttonGo.GetComponent<Button>().onClick.AddListener(() => clicked = true);

            GameObjectFinder.InvalidateCache();

            var result = InputAutomationSkills.TapKey(name: "SubmitButton", key: "Return");

            Assert.IsTrue(GetProperty<bool>(result, "success"));
            Assert.IsTrue(clicked);
        }

        private static void CreateEventSystem()
        {
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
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
            return buttonGo;
        }

        private static GameObject CreateInputField(string name)
        {
            var inputGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField));
            inputGo.transform.SetParent(GameObject.Find("Canvas").transform, false);

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(inputGo.transform, false);
            var text = textGo.GetComponent<Text>();
            text.supportRichText = false;

            var inputField = inputGo.GetComponent<InputField>();
            inputField.textComponent = text;
            inputField.text = string.Empty;
            return inputGo;
        }

        private static T GetProperty<T>(object target, string name)
        {
            var property = target.GetType().GetProperty(name);
            Assert.IsNotNull(property, $"Property '{name}' not found.");
            return (T)property.GetValue(target);
        }

        private sealed class PointerProbe : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
        {
            public int PointerDownCount { get; private set; }
            public int PointerUpCount { get; private set; }
            public int PointerClickCount { get; private set; }

            public void OnPointerDown(PointerEventData eventData)
            {
                PointerDownCount++;
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                PointerUpCount++;
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                PointerClickCount++;
            }
        }

        private sealed class DragProbe : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
        {
            public int BeginDragCount { get; private set; }
            public int DragCount { get; private set; }
            public int EndDragCount { get; private set; }

            public void OnBeginDrag(PointerEventData eventData)
            {
                BeginDragCount++;
            }

            public void OnDrag(PointerEventData eventData)
            {
                DragCount++;
            }

            public void OnEndDrag(PointerEventData eventData)
            {
                EndDragCount++;
            }
        }
    }
}
