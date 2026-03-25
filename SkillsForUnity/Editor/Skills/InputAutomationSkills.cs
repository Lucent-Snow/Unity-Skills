using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.UIElements;
using UGuiButton = UnityEngine.UI.Button;

namespace UnitySkills
{
    /// <summary>
    /// Semantic input automation for runtime UI targets.
    /// </summary>
    public static class InputAutomationSkills
    {
        private static readonly Dictionary<int, PointerSession> PointerSessions = new Dictionary<int, PointerSession>();

        private static bool _tmpTypesCached;
        private static Type _tmpInputFieldType;

        [UnitySkill("key_down", "Dispatch a key down event to a runtime UI element. UI Toolkit supported; UGUI returns a clear limitation error.")]
        public static object KeyDown(
            string system = "auto",
            string key = null,
            string modifiers = null,
            string text = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            if (Validate.Required(key, "key") is object keyError)
                return keyError;

            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, allowEmpty: false);
            if (query.Error != null)
                return query.Error;

            var resolved = ResolveTarget(query);
            if (resolved.Error != null)
                return resolved.Error;

            if (resolved.System != "uitk")
                return new { error = "key_down currently supports UI Toolkit targets only. Use interact_ui for UGUI text/value changes." };

            if (!TryParseKeyCode(key, out var keyCode))
                return new { error = $"Unsupported key: {key}" };

            var character = ResolveCharacter(keyCode, text, modifiers);
            var eventModifiers = ParseModifiers(modifiers);

            using (var evt = KeyDownEvent.GetPooled(character, keyCode, eventModifiers))
            {
                evt.target = resolved.Element;
                resolved.Element.SendEvent(evt);
            }

            return CreateResponse(resolved, "key_down", key: keyCode.ToString(), text: character == '\0' ? null : character.ToString());
        }

        [UnitySkill("key_up", "Dispatch a key up event to a runtime UI element. UI Toolkit supported; UGUI returns a clear limitation error.")]
        public static object KeyUp(
            string system = "auto",
            string key = null,
            string modifiers = null,
            string text = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            if (Validate.Required(key, "key") is object keyError)
                return keyError;

            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, allowEmpty: false);
            if (query.Error != null)
                return query.Error;

            var resolved = ResolveTarget(query);
            if (resolved.Error != null)
                return resolved.Error;

            if (resolved.System != "uitk")
                return new { error = "key_up currently supports UI Toolkit targets only. Use interact_ui for UGUI text/value changes." };

            if (!TryParseKeyCode(key, out var keyCode))
                return new { error = $"Unsupported key: {key}" };

            var character = ResolveCharacter(keyCode, text, modifiers);
            var eventModifiers = ParseModifiers(modifiers);

            using (var evt = KeyUpEvent.GetPooled(character, keyCode, eventModifiers))
            {
                evt.target = resolved.Element;
                resolved.Element.SendEvent(evt);
            }

            return CreateResponse(resolved, "key_up", key: keyCode.ToString(), text: character == '\0' ? null : character.ToString());
        }

        [UnitySkill("tap_key", "Tap a key on a runtime UI element. UI Toolkit receives keyboard events; UGUI supports semantic submit/text-entry fallbacks.")]
        public static object TapKey(
            string system = "auto",
            string key = null,
            string modifiers = null,
            string text = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            if (Validate.Required(key, "key") is object keyError)
                return keyError;

            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, allowEmpty: false);
            if (query.Error != null)
                return query.Error;

            var resolved = ResolveTarget(query);
            if (resolved.Error != null)
                return resolved.Error;

            if (!TryParseKeyCode(key, out var keyCode))
                return new { error = $"Unsupported key: {key}" };

            if (resolved.System == "uitk")
            {
                var character = ResolveCharacter(keyCode, text, modifiers);
                var eventModifiers = ParseModifiers(modifiers);

                using (var down = KeyDownEvent.GetPooled(character, keyCode, eventModifiers))
                {
                    down.target = resolved.Element;
                    resolved.Element.SendEvent(down);
                }

                using (var up = KeyUpEvent.GetPooled(character, keyCode, eventModifiers))
                {
                    up.target = resolved.Element;
                    resolved.Element.SendEvent(up);
                }

                return CreateResponse(resolved, "tap_key", key: keyCode.ToString(), text: character == '\0' ? null : character.ToString());
            }

            var semanticError = ApplyUGuiTapKey(resolved.GameObject, keyCode, text, modifiers);
            if (semanticError != null)
                return semanticError;

            return CreateResponse(resolved, "tap_key", key: keyCode.ToString(), text: text);
        }

        [UnitySkill("pointer_down", "Dispatch pointer down to a runtime UI element and keep pointer state for later move/up calls.")]
        public static object PointerDown(
            string system = "auto",
            int pointerId = 0,
            string button = "left",
            float? x = null,
            float? y = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, allowEmpty: false);
            if (query.Error != null)
                return query.Error;

            var resolved = ResolveTarget(query);
            if (resolved.Error != null)
                return resolved.Error;

            var buttonIndex = ParsePointerButton(button);
            if (buttonIndex < 0)
                return new { error = $"Unsupported button: {button}" };

            return resolved.System == "uitk"
                ? PointerDownUitk(resolved, pointerId, buttonIndex, x, y)
                : PointerDownUGui(resolved, pointerId, buttonIndex, x, y);
        }

        [UnitySkill("pointer_move", "Dispatch pointer move. If no target is provided, continues the existing pointer session.")]
        public static object PointerMove(
            string system = "auto",
            int pointerId = 0,
            float? x = null,
            float? y = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            if (!TryResolvePointerTarget(pointerId, system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, out var resolved, out var session, out var error))
                return error;

            return resolved.System == "uitk"
                ? PointerMoveUitk(resolved, session, x, y)
                : PointerMoveUGui(resolved, session, x, y);
        }

        [UnitySkill("pointer_up", "Dispatch pointer up and finish the current pointer session.")]
        public static object PointerUp(
            string system = "auto",
            int pointerId = 0,
            float? x = null,
            float? y = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            if (!TryResolvePointerTarget(pointerId, system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, out var resolved, out var session, out var error))
                return error;

            try
            {
                return resolved.System == "uitk"
                    ? PointerUpUitk(resolved, session, x, y)
                    : PointerUpUGui(resolved, session, x, y);
            }
            finally
            {
                PointerSessions.Remove(pointerId);
            }
        }

        [UnitySkill("drag", "Perform a complete pointer down/move/up drag sequence on a runtime UI element.")]
        public static object Drag(
            string system = "auto",
            int pointerId = 0,
            string button = "left",
            float startX = 0f,
            float startY = 0f,
            float endX = 0f,
            float endY = 0f,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            var down = PointerDown(system, pointerId, button, startX, startY, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName);
            if (ExtractError(down) != null)
                return down;

            var move = PointerMove(system, pointerId, endX, endY, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName);
            if (ExtractError(move) != null)
            {
                PointerSessions.Remove(pointerId);
                return move;
            }

            var up = PointerUp(system, pointerId, endX, endY, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName);
            if (ExtractError(up) != null)
                return up;

            return new
            {
                success = true,
                action = "drag",
                pointerId,
                endPosition = new { x = endX, y = endY },
                started = down,
                moved = move,
                completed = up
            };
        }

        private static object PointerDownUGui(ResolvedInputTarget resolved, int pointerId, int buttonIndex, float? x, float? y)
        {
            var eventSystem = EnsureEventSystem();
            var position = ResolveUGuiPosition(resolved.GameObject, x, y);
            var eventData = CreatePointerEventData(eventSystem, pointerId, buttonIndex, position, position, Vector2.zero);
            eventData.pointerPress = resolved.GameObject;
            eventData.rawPointerPress = resolved.GameObject;
            eventData.pointerDrag = resolved.GameObject;
            eventData.eligibleForClick = true;

            ExecuteEvents.Execute(resolved.GameObject, eventData, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(resolved.GameObject, eventData, ExecuteEvents.initializePotentialDrag);

            PointerSessions[pointerId] = new PointerSession
            {
                PointerId = pointerId,
                Button = buttonIndex,
                System = "ugui",
                GameObject = resolved.GameObject,
                Query = resolved.Query,
                LastPosition = position,
                PressPosition = position
            };

            return CreateResponse(resolved, "pointer_down", pointerId: pointerId, button: buttonIndex, x: position.x, y: position.y);
        }

        private static object PointerMoveUGui(ResolvedInputTarget resolved, PointerSession session, float? x, float? y)
        {
            var eventSystem = EnsureEventSystem();
            var position = ResolveUGuiPosition(resolved.GameObject, x, y, session.LastPosition);
            var delta = position - session.LastPosition;
            var eventData = CreatePointerEventData(eventSystem, session.PointerId, session.Button, position, session.PressPosition, delta);
            eventData.pointerPress = session.GameObject;
            eventData.rawPointerPress = session.GameObject;
            eventData.pointerDrag = session.GameObject;

            if (!session.Dragging && delta.sqrMagnitude > 0f)
            {
                ExecuteEvents.Execute(session.GameObject, eventData, ExecuteEvents.beginDragHandler);
                session.Dragging = true;
            }

            if (session.Dragging)
            {
                eventData.dragging = true;
                ExecuteEvents.Execute(session.GameObject, eventData, ExecuteEvents.dragHandler);
                session.HasMoved = true;
            }

            session.LastPosition = position;
            return CreateResponse(resolved, "pointer_move", pointerId: session.PointerId, button: session.Button, x: position.x, y: position.y);
        }

        private static object PointerUpUGui(ResolvedInputTarget resolved, PointerSession session, float? x, float? y)
        {
            var eventSystem = EnsureEventSystem();
            var position = ResolveUGuiPosition(resolved.GameObject, x, y, session.LastPosition);
            var delta = position - session.LastPosition;
            var eventData = CreatePointerEventData(eventSystem, session.PointerId, session.Button, position, session.PressPosition, delta);
            eventData.pointerPress = session.GameObject;
            eventData.rawPointerPress = session.GameObject;
            eventData.pointerDrag = session.GameObject;
            eventData.dragging = session.Dragging;

            ExecuteEvents.Execute(session.GameObject, eventData, ExecuteEvents.pointerUpHandler);

            if (session.Dragging)
                ExecuteEvents.Execute(session.GameObject, eventData, ExecuteEvents.endDragHandler);
            else
                ExecuteEvents.Execute(session.GameObject, eventData, ExecuteEvents.pointerClickHandler);

            return CreateResponse(resolved, "pointer_up", pointerId: session.PointerId, button: session.Button, x: position.x, y: position.y);
        }

        private static object PointerDownUitk(ResolvedInputTarget resolved, int pointerId, int buttonIndex, float? x, float? y)
        {
            var position = ResolveUitkPosition(resolved.Element, x, y);

            using (var evt = MouseDownEvent.GetPooled(CreateMouseEvent(EventType.MouseDown, position, buttonIndex)))
            {
                evt.target = resolved.Element;
                resolved.Element.SendEvent(evt);
            }

            resolved.Element.CaptureMouse();
            PointerSessions[pointerId] = new PointerSession
            {
                PointerId = pointerId,
                Button = buttonIndex,
                System = "uitk",
                Document = resolved.Document,
                Element = resolved.Element,
                Query = resolved.Query,
                LastPosition = position,
                PressPosition = position
            };

            return CreateResponse(resolved, "pointer_down", pointerId: pointerId, button: buttonIndex, x: position.x, y: position.y);
        }

        private static object PointerMoveUitk(ResolvedInputTarget resolved, PointerSession session, float? x, float? y)
        {
            var position = ResolveUitkPosition(resolved.Element, x, y, session.LastPosition);
            var delta = position - session.LastPosition;

            using (var evt = MouseMoveEvent.GetPooled(CreateMouseEvent(EventType.MouseMove, position, session.Button, delta)))
            {
                evt.target = resolved.Element;
                resolved.Element.SendEvent(evt);
            }

            session.LastPosition = position;
            session.HasMoved |= delta.sqrMagnitude > 0f;
            return CreateResponse(resolved, "pointer_move", pointerId: session.PointerId, button: session.Button, x: position.x, y: position.y);
        }

        private static object PointerUpUitk(ResolvedInputTarget resolved, PointerSession session, float? x, float? y)
        {
            var position = ResolveUitkPosition(resolved.Element, x, y, session.LastPosition);

            using (var evt = MouseUpEvent.GetPooled(CreateMouseEvent(EventType.MouseUp, position, session.Button, position - session.LastPosition)))
            {
                evt.target = resolved.Element;
                resolved.Element.SendEvent(evt);
            }

            if (resolved.Element.HasMouseCapture())
                resolved.Element.ReleaseMouse();

            return CreateResponse(resolved, "pointer_up", pointerId: session.PointerId, button: session.Button, x: position.x, y: position.y);
        }

        private static bool TryResolvePointerTarget(
            int pointerId,
            string system,
            string name,
            int instanceId,
            string path,
            string documentName,
            int documentInstanceId,
            string documentPath,
            string elementName,
            out ResolvedInputTarget resolved,
            out PointerSession session,
            out object error)
        {
            resolved = null;
            error = null;

            PointerSessions.TryGetValue(pointerId, out session);
            var hasSelectors = !string.IsNullOrEmpty(name) || instanceId != 0 || !string.IsNullOrEmpty(path) ||
                               !string.IsNullOrEmpty(documentName) || documentInstanceId != 0 || !string.IsNullOrEmpty(documentPath) ||
                               !string.IsNullOrEmpty(elementName);

            if (!hasSelectors)
            {
                if (session == null)
                {
                    error = new { error = $"Pointer session not found: {pointerId}" };
                    return false;
                }

                resolved = session.System == "uitk"
                    ? ResolveStoredUitkTarget(session)
                    : ResolveStoredUGuiTarget(session);

                error = resolved.Error;
                return error == null;
            }

            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName, allowEmpty: false);
            if (query.Error != null)
            {
                error = query.Error;
                return false;
            }

            if (session == null)
            {
                error = new { error = $"Pointer session not found: {pointerId}. Call pointer_down first." };
                return false;
            }

            resolved = ResolveTarget(query);
            error = resolved.Error;
            return error == null;
        }

        private static ResolvedInputTarget ResolveStoredUGuiTarget(PointerSession session)
        {
            if (session.GameObject == null)
                return new ResolvedInputTarget { Error = new { error = $"Pointer target no longer exists: {session.PointerId}" } };

            return new ResolvedInputTarget
            {
                System = "ugui",
                GameObject = session.GameObject,
                Query = session.Query,
                Path = GameObjectFinder.GetCachedPath(session.GameObject)
            };
        }

        private static ResolvedInputTarget ResolveStoredUitkTarget(PointerSession session)
        {
            if (session.Element == null)
                return new ResolvedInputTarget { Error = new { error = $"Pointer target no longer exists: {session.PointerId}" } };

            return new ResolvedInputTarget
            {
                System = "uitk",
                Document = session.Document,
                Element = session.Element,
                Query = session.Query,
                Path = session.Document != null ? GameObjectFinder.GetCachedPath(session.Document.gameObject) : null,
                ElementPath = BuildVisualElementPath(session.Element)
            };
        }

        private static object ApplyUGuiTapKey(GameObject go, KeyCode keyCode, string text, string modifiers)
        {
            CacheTmpTypes();

            if (go == null)
                return new { error = "Target not found." };

            var button = go.GetComponent<UGuiButton>();
            if (button != null && (keyCode == KeyCode.Return || keyCode == KeyCode.KeypadEnter || keyCode == KeyCode.Space))
            {
                button.onClick.Invoke();
                return null;
            }

            var inputField = go.GetComponent<InputField>();
            if (inputField != null)
            {
                inputField.text = ApplyTextEdit(inputField.text, keyCode, text, modifiers);
                return null;
            }

            var tmpInputField = _tmpInputFieldType != null ? go.GetComponent(_tmpInputFieldType) : null;
            if (tmpInputField != null)
            {
                var current = _tmpInputFieldType.GetProperty("text")?.GetValue(tmpInputField)?.ToString() ?? string.Empty;
                var next = ApplyTextEdit(current, keyCode, text, modifiers);
                _tmpInputFieldType.GetProperty("text")?.SetValue(tmpInputField, next);
                return null;
            }

            return new { error = $"UGUI tap_key currently supports Button submit and InputField/TMP_InputField text entry. Target '{go.name}' is not supported." };
        }

        private static string ApplyTextEdit(string current, KeyCode keyCode, string text, string modifiers)
        {
            current = current ?? string.Empty;

            if (keyCode == KeyCode.Backspace)
                return current.Length > 0 ? current.Substring(0, current.Length - 1) : current;
            if (keyCode == KeyCode.Delete)
                return string.Empty;
            if (keyCode == KeyCode.Return || keyCode == KeyCode.KeypadEnter)
                return current + "\n";
            if (keyCode == KeyCode.Tab)
                return current + "\t";

            var resolvedText = !string.IsNullOrEmpty(text) ? text : ResolveCharacter(keyCode, null, modifiers).ToString();
            if (string.IsNullOrEmpty(resolvedText) || resolvedText == "\0")
                return current;

            return current + resolvedText;
        }

        private static PointerEventData CreatePointerEventData(EventSystem eventSystem, int pointerId, int button, Vector2 position, Vector2 pressPosition, Vector2 delta)
        {
            return new PointerEventData(eventSystem)
            {
                pointerId = pointerId,
                button = (PointerEventData.InputButton)button,
                position = position,
                pressPosition = pressPosition,
                delta = delta,
                clickCount = 1
            };
        }

        private static Event CreateMouseEvent(EventType eventType, Vector2 position, int button, Vector2? delta = null)
        {
            return new Event
            {
                type = eventType,
                mousePosition = position,
                button = button,
                delta = delta ?? Vector2.zero,
                clickCount = 1
            };
        }

        private static EventSystem EnsureEventSystem()
        {
            if (EventSystem.current != null)
                return EventSystem.current;

            var existing = FindHelper.FindAll<EventSystem>(includeInactive: true).FirstOrDefault();
            if (existing != null)
                return existing;

            var go = new GameObject("__UnitySkillsEventSystem", typeof(EventSystem), typeof(StandaloneInputModule))
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            return go.GetComponent<EventSystem>();
        }

        private static Vector2 ResolveUGuiPosition(GameObject go, float? x, float? y, Vector2? fallback = null)
        {
            if (x.HasValue || y.HasValue)
                return new Vector2(x ?? 0f, y ?? 0f);
            if (fallback.HasValue)
                return fallback.Value;
            return Vector2.zero;
        }

        private static Vector2 ResolveUitkPosition(VisualElement element, float? x, float? y, Vector2? fallback = null)
        {
            if (x.HasValue || y.HasValue)
                return new Vector2(x ?? 0f, y ?? 0f);
            if (fallback.HasValue)
                return fallback.Value;
            var center = element.worldBound.center;
            return new Vector2(center.x, center.y);
        }

        private static InputTargetQuery BuildQuery(
            string system,
            string name,
            int instanceId,
            string path,
            string documentName,
            int documentInstanceId,
            string documentPath,
            string elementName,
            bool allowEmpty)
        {
            var normalizedSystem = NormalizeSystem(system);
            if (normalizedSystem == null)
            {
                return new InputTargetQuery
                {
                    Error = new { error = $"Unsupported system: {system}. Use auto, ugui, or uitk." }
                };
            }

            var hasUguiSelector = !string.IsNullOrEmpty(name) || instanceId != 0 || !string.IsNullOrEmpty(path);
            var hasUitkSelector = !string.IsNullOrEmpty(elementName) || !string.IsNullOrEmpty(documentName) ||
                                  documentInstanceId != 0 || !string.IsNullOrEmpty(documentPath);

            if (!allowEmpty)
            {
                if (normalizedSystem == "ugui" && !hasUguiSelector)
                {
                    return new InputTargetQuery
                    {
                        Error = new { error = "UGUI target requires name, instanceId, or path." }
                    };
                }

                if (normalizedSystem == "uitk" && string.IsNullOrEmpty(elementName))
                {
                    return new InputTargetQuery
                    {
                        Error = new { error = "UI Toolkit target requires elementName." }
                    };
                }

                if (normalizedSystem == "auto" && !hasUguiSelector && !hasUitkSelector)
                {
                    return new InputTargetQuery
                    {
                        Error = new { error = "Target requires name/instanceId/path for UGUI or elementName/documentName/documentPath for UI Toolkit." }
                    };
                }
            }

            return new InputTargetQuery
            {
                System = normalizedSystem,
                Name = name,
                InstanceId = instanceId,
                Path = path,
                DocumentName = documentName,
                DocumentInstanceId = documentInstanceId,
                DocumentPath = documentPath,
                ElementName = elementName
            };
        }

        private static ResolvedInputTarget ResolveTarget(InputTargetQuery query)
        {
            if (query.System == "ugui")
                return ResolveUGuiTarget(query);
            if (query.System == "uitk")
                return ResolveUitkTarget(query);

            var hasUitkSelector = !string.IsNullOrEmpty(query.ElementName) ||
                                  !string.IsNullOrEmpty(query.DocumentName) ||
                                  query.DocumentInstanceId != 0 ||
                                  !string.IsNullOrEmpty(query.DocumentPath);
            return hasUitkSelector ? ResolveUitkTarget(query) : ResolveUGuiTarget(query);
        }

        private static ResolvedInputTarget ResolveUGuiTarget(InputTargetQuery query)
        {
            var go = GameObjectFinder.Find(query.Name, query.InstanceId, query.Path);
            if (go == null)
                return new ResolvedInputTarget { Error = CreateNotFoundError(query), Query = query };

            return new ResolvedInputTarget
            {
                System = "ugui",
                GameObject = go,
                Query = query,
                Path = GameObjectFinder.GetCachedPath(go)
            };
        }

        private static ResolvedInputTarget ResolveUitkTarget(InputTargetQuery query)
        {
            var documentError = TryResolveDocument(query, out var document);
            if (documentError != null)
                return new ResolvedInputTarget { Error = documentError, Query = query };

            if (document == null)
                return new ResolvedInputTarget { Error = CreateNotFoundError(query), Query = query };

            var root = document.rootVisualElement;
            if (root == null)
            {
                return new ResolvedInputTarget
                {
                    Error = new { error = $"UIDocument '{document.gameObject.name}' has no active rootVisualElement." },
                    Query = query
                };
            }

            var element = FindVisualElementByName(root, query.ElementName);
            if (element == null)
                return new ResolvedInputTarget { Error = CreateNotFoundError(query), Query = query };

            return new ResolvedInputTarget
            {
                System = "uitk",
                Document = document,
                Element = element,
                Query = query,
                Path = GameObjectFinder.GetCachedPath(document.gameObject),
                ElementPath = BuildVisualElementPath(element)
            };
        }

        private static object TryResolveDocument(InputTargetQuery query, out UIDocument document)
        {
            document = null;

            if (!string.IsNullOrEmpty(query.DocumentName) || query.DocumentInstanceId != 0 || !string.IsNullOrEmpty(query.DocumentPath))
            {
                var go = GameObjectFinder.Find(query.DocumentName, query.DocumentInstanceId, query.DocumentPath);
                if (go == null)
                    return CreateNotFoundError(query);

                document = go.GetComponent<UIDocument>();
                if (document == null)
                    return new { error = $"GameObject '{go.name}' does not have a UIDocument component." };
                return null;
            }

            var documents = FindHelper.FindAll<UIDocument>(includeInactive: true)
                .Where(doc => doc != null && doc.gameObject.scene.IsValid() && doc.gameObject.scene.isLoaded)
                .Distinct()
                .ToList();

            if (documents.Count > 1)
                return new { error = "Multiple UIDocuments found. Provide documentName, documentInstanceId, or documentPath." };

            document = documents.FirstOrDefault();
            return null;
        }

        private static object CreateNotFoundError(InputTargetQuery query)
        {
            if (!string.IsNullOrEmpty(query.ElementName))
                return new { error = $"UI element not found: {query.ElementName}" };
            if (!string.IsNullOrEmpty(query.Name))
                return new { error = $"GameObject not found: {query.Name}" };
            if (query.InstanceId != 0)
                return new { error = $"GameObject not found: instanceId={query.InstanceId}" };
            if (!string.IsNullOrEmpty(query.Path))
                return new { error = $"GameObject not found: {query.Path}" };
            return new { error = "Target not found." };
        }

        private static VisualElement FindVisualElementByName(VisualElement root, string elementName)
        {
            if (root == null || string.IsNullOrEmpty(elementName))
                return null;

            if (string.Equals(root.name, elementName, StringComparison.Ordinal))
                return root;

            return root.Query<VisualElement>(name: elementName).Build().First();
        }

        private static string BuildVisualElementPath(VisualElement element)
        {
            if (element == null)
                return null;

            var parts = new List<string>();
            var current = element;
            while (current != null)
            {
                parts.Add(string.IsNullOrEmpty(current.name) ? current.GetType().Name : current.name);
                current = current.hierarchy.parent;
            }

            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string NormalizeSystem(string system)
        {
            var raw = string.IsNullOrWhiteSpace(system) ? "auto" : system.Trim().ToLowerInvariant();
            return raw == "auto" || raw == "ugui" || raw == "uitk" ? raw : null;
        }

        private static bool TryParseKeyCode(string key, out KeyCode keyCode)
        {
            keyCode = KeyCode.None;
            if (string.IsNullOrWhiteSpace(key))
                return false;

            var trimmed = key.Trim();
            if (Enum.TryParse(trimmed, true, out keyCode))
                return true;

            if (trimmed.Length == 1)
            {
                var c = trimmed[0];
                if (char.IsLetter(c) && Enum.TryParse(char.ToUpperInvariant(c).ToString(), out keyCode))
                    return true;
                if (char.IsDigit(c) && Enum.TryParse("Alpha" + c, out keyCode))
                    return true;
                if (c == ' ')
                {
                    keyCode = KeyCode.Space;
                    return true;
                }
            }

            if (string.Equals(trimmed, "Enter", StringComparison.OrdinalIgnoreCase))
            {
                keyCode = KeyCode.Return;
                return true;
            }

            return false;
        }

        private static EventModifiers ParseModifiers(string modifiers)
        {
            if (string.IsNullOrWhiteSpace(modifiers))
                return EventModifiers.None;

            var result = EventModifiers.None;
            foreach (var token in modifiers.Split(new[] { ',', '|', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (token.Trim().ToLowerInvariant())
                {
                    case "shift":
                        result |= EventModifiers.Shift;
                        break;
                    case "ctrl":
                    case "control":
                        result |= EventModifiers.Control;
                        break;
                    case "alt":
                        result |= EventModifiers.Alt;
                        break;
                    case "cmd":
                    case "command":
                        result |= EventModifiers.Command;
                        break;
                }
            }

            return result;
        }

        private static char ResolveCharacter(KeyCode keyCode, string text, string modifiers)
        {
            if (!string.IsNullOrEmpty(text))
                return text[0];

            var shift = ParseModifiers(modifiers).HasFlag(EventModifiers.Shift);

            if (keyCode >= KeyCode.A && keyCode <= KeyCode.Z)
            {
                var offset = keyCode - KeyCode.A;
                return (char)((shift ? 'A' : 'a') + offset);
            }

            if (keyCode >= KeyCode.Alpha0 && keyCode <= KeyCode.Alpha9)
                return (char)('0' + (keyCode - KeyCode.Alpha0));

            if (keyCode == KeyCode.Space)
                return ' ';
            if (keyCode == KeyCode.Tab)
                return '\t';
            if (keyCode == KeyCode.Return || keyCode == KeyCode.KeypadEnter)
                return '\n';

            return '\0';
        }

        private static int ParsePointerButton(string button)
        {
            var raw = string.IsNullOrWhiteSpace(button) ? "left" : button.Trim().ToLowerInvariant();
            if (raw == "left" || raw == "0")
                return 0;
            if (raw == "right" || raw == "1")
                return 1;
            if (raw == "middle" || raw == "2")
                return 2;
            return -1;
        }

        private static void CacheTmpTypes()
        {
            if (_tmpTypesCached)
                return;

            _tmpInputFieldType = Type.GetType("TMPro.TMP_InputField, Unity.TextMeshPro");
            _tmpTypesCached = true;
        }

        private static object ExtractError(object result)
        {
            return result?.GetType().GetProperty("error")?.GetValue(result);
        }

        private static object CreateResponse(ResolvedInputTarget resolved, string action, string key = null, string text = null, int? pointerId = null, int? button = null, float? x = null, float? y = null)
        {
            return new
            {
                success = true,
                action,
                system = resolved.System,
                key,
                text,
                pointerId,
                button,
                position = x.HasValue || y.HasValue ? new { x = x ?? 0f, y = y ?? 0f } : null,
                name = resolved.GameObject != null ? resolved.GameObject.name : null,
                instanceId = resolved.GameObject != null ? resolved.GameObject.GetInstanceID() : 0,
                path = resolved.Path,
                documentName = resolved.Document != null ? resolved.Document.gameObject.name : null,
                documentInstanceId = resolved.Document != null ? resolved.Document.gameObject.GetInstanceID() : 0,
                documentPath = resolved.Document != null ? GameObjectFinder.GetCachedPath(resolved.Document.gameObject) : null,
                elementName = resolved.Element != null ? resolved.Element.name : null,
                elementPath = resolved.ElementPath
            };
        }

        private sealed class InputTargetQuery
        {
            public string System;
            public string Name;
            public int InstanceId;
            public string Path;
            public string DocumentName;
            public int DocumentInstanceId;
            public string DocumentPath;
            public string ElementName;
            public object Error;
        }

        private sealed class ResolvedInputTarget
        {
            public string System;
            public InputTargetQuery Query;
            public GameObject GameObject;
            public UIDocument Document;
            public VisualElement Element;
            public string Path;
            public string ElementPath;
            public object Error;
        }

        private sealed class PointerSession
        {
            public int PointerId;
            public int Button;
            public string System;
            public GameObject GameObject;
            public UIDocument Document;
            public VisualElement Element;
            public InputTargetQuery Query;
            public Vector2 PressPosition;
            public Vector2 LastPosition;
            public bool Dragging;
            public bool HasMoved;
        }
    }
}
