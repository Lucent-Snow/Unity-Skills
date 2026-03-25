using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.UIElements;
using UGuiButton = UnityEngine.UI.Button;
using UGuiDropdown = UnityEngine.UI.Dropdown;
using UGuiInputField = UnityEngine.UI.InputField;
using UGuiScrollbar = UnityEngine.UI.Scrollbar;
using UGuiScrollRect = UnityEngine.UI.ScrollRect;
using UGuiSelectable = UnityEngine.UI.Selectable;
using UGuiSlider = UnityEngine.UI.Slider;
using UGuiToggle = UnityEngine.UI.Toggle;
using UitkButton = UnityEngine.UIElements.Button;
using UitkDropdownField = UnityEngine.UIElements.DropdownField;
using UitkScrollView = UnityEngine.UIElements.ScrollView;
using UitkSlider = UnityEngine.UIElements.Slider;
using UitkSliderInt = UnityEngine.UIElements.SliderInt;
using UitkTextField = UnityEngine.UIElements.TextField;
using UitkToggle = UnityEngine.UIElements.Toggle;

namespace UnitySkills
{
    /// <summary>
    /// Runtime UI interaction and inspection skills shared by UGUI and UI Toolkit.
    /// </summary>
    public static class RuntimeUISkills
    {
        private static readonly Dictionary<string, UiWaitJob> WaitJobs = new Dictionary<string, UiWaitJob>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan CompletedJobRetention = TimeSpan.FromMinutes(10);

        private static bool _tmpTypesCached;
        private static Type _tmpTextType;
        private static Type _tmpInputFieldType;
        private static Type _tmpDropdownType;

        [InitializeOnLoadMethod]
        private static void Initialize()
        {
            CacheTmpTypes();
            EditorApplication.update -= UpdateWaitJobs;
            EditorApplication.update += UpdateWaitJobs;
        }

        [UnitySkill("interact_ui", "Interact with a live runtime UI element in UGUI or UI Toolkit. Supported actions: click, set_text, set_value, set_index.")]
        public static object InteractUI(
            string system = "auto",
            string action = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null,
            string text = null,
            string value = null,
            int? index = null)
        {
            if (Validate.Required(action, "action") is object actionError)
                return actionError;

            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName);
            if (query.Error != null)
                return query.Error;

            var resolved = ResolveTarget(query, allowMissing: false);
            if (resolved.Error != null)
                return resolved.Error;
            if (!resolved.Exists)
                return CreateNotFoundError(query);

            var interactionError = ApplyInteraction(resolved, action, text, value, index);
            if (interactionError != null)
                return interactionError;

            var state = ReadState(resolved);
            return CreateStateResponse(state, action);
        }

        [UnitySkill("ui_get_element_state", "Get live state for a runtime UI element in UGUI or UI Toolkit.")]
        public static object UIGetElementState(
            string system = "auto",
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null)
        {
            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName);
            if (query.Error != null)
                return query.Error;

            var resolved = ResolveTarget(query, allowMissing: true);
            if (resolved.Error != null)
                return resolved.Error;

            var state = ReadState(resolved);
            return CreateStateResponse(state);
        }

        [UnitySkill("ui_wait_for_element", "Wait asynchronously for a runtime UI condition. Returns a jobId while running; call again with jobId to poll.")]
        public static object UIWaitForElement(
            string jobId = null,
            string system = "auto",
            string name = null,
            int instanceId = 0,
            string path = null,
            string documentName = null,
            int documentInstanceId = 0,
            string documentPath = null,
            string elementName = null,
            string condition = "exists",
            string textEquals = null,
            string valueEquals = null,
            float timeoutSeconds = 5f,
            int pollIntervalMs = 200)
        {
            if (!string.IsNullOrEmpty(jobId))
            {
                CleanupExpiredJobs();
                if (!WaitJobs.TryGetValue(jobId, out var existingJob))
                    return new { error = $"Wait job not found: {jobId}" };
                if (!string.IsNullOrEmpty(existingJob.Error))
                    return new { error = existingJob.Error };
                return CreateWaitJobResponse(existingJob);
            }

            if (timeoutSeconds <= 0f)
                return new { error = "timeoutSeconds must be greater than 0" };
            if (pollIntervalMs < 16)
                return new { error = "pollIntervalMs must be at least 16" };

            var query = BuildQuery(system, name, instanceId, path, documentName, documentInstanceId, documentPath, elementName);
            if (query.Error != null)
                return query.Error;

            var normalizedCondition = NormalizeCondition(condition);
            if (normalizedCondition == null)
                return new { error = $"Unsupported condition: {condition}" };

            var evaluation = EvaluateCondition(query, normalizedCondition, textEquals, valueEquals);
            if (evaluation.Error != null)
                return evaluation.Error;
            if (evaluation.Matched)
                return CreateImmediateWaitResponse(normalizedCondition, timeoutSeconds, pollIntervalMs, evaluation.State);

            var now = EditorApplication.timeSinceStartup;
            var newJob = new UiWaitJob
            {
                JobId = Guid.NewGuid().ToString("N").Substring(0, 8),
                Query = query,
                Condition = normalizedCondition,
                TextEquals = textEquals,
                ValueEquals = valueEquals,
                TimeoutSeconds = timeoutSeconds,
                PollIntervalMs = pollIntervalMs,
                CreatedAt = now,
                LastUpdatedAt = now,
                NextPollAt = now + (pollIntervalMs / 1000.0),
                Status = "running",
                LastState = evaluation.State
            };

            WaitJobs[newJob.JobId] = newJob;
            CleanupExpiredJobs();
            return CreateWaitJobResponse(newJob);
        }

        private static UiTargetQuery BuildQuery(
            string system,
            string name,
            int instanceId,
            string path,
            string documentName,
            int documentInstanceId,
            string documentPath,
            string elementName)
        {
            var normalizedSystem = NormalizeSystem(system);
            if (normalizedSystem == null)
            {
                return new UiTargetQuery
                {
                    Error = new { error = $"Unsupported system: {system}. Use auto, ugui, or uitk." }
                };
            }

            var hasUguiSelector = !string.IsNullOrEmpty(name) || instanceId != 0 || !string.IsNullOrEmpty(path);
            var hasUitkSelector = !string.IsNullOrEmpty(elementName) || !string.IsNullOrEmpty(documentName) ||
                                  documentInstanceId != 0 || !string.IsNullOrEmpty(documentPath);

            if (normalizedSystem == "ugui" && !hasUguiSelector)
            {
                return new UiTargetQuery
                {
                    Error = new { error = "UGUI target requires name, instanceId, or path." }
                };
            }

            if (normalizedSystem == "uitk" && string.IsNullOrEmpty(elementName))
            {
                return new UiTargetQuery
                {
                    Error = new { error = "UI Toolkit target requires elementName." }
                };
            }

            if (normalizedSystem == "auto" && !hasUguiSelector && !hasUitkSelector)
            {
                return new UiTargetQuery
                {
                    Error = new { error = "Target requires name/instanceId/path for UGUI or elementName/documentName/documentPath for UI Toolkit." }
                };
            }

            return new UiTargetQuery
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

        private static ResolvedUiTarget ResolveTarget(UiTargetQuery query, bool allowMissing)
        {
            if (query.System == "ugui")
                return ResolveUGuiTarget(query, allowMissing);

            if (query.System == "uitk")
                return ResolveUitkTarget(query, allowMissing);

            var hasUitkSelector = !string.IsNullOrEmpty(query.ElementName) ||
                                  !string.IsNullOrEmpty(query.DocumentName) ||
                                  query.DocumentInstanceId != 0 ||
                                  !string.IsNullOrEmpty(query.DocumentPath);

            if (hasUitkSelector)
            {
                var uitkResult = ResolveUitkTarget(query, allowMissing);
                if (uitkResult.Error != null)
                    return uitkResult;
                if (uitkResult.Exists)
                    return uitkResult;
                if (string.IsNullOrEmpty(query.Name) && query.InstanceId == 0 && string.IsNullOrEmpty(query.Path))
                    return uitkResult;
            }

            return ResolveUGuiTarget(query, allowMissing);
        }

        private static ResolvedUiTarget ResolveUGuiTarget(UiTargetQuery query, bool allowMissing)
        {
            var go = GameObjectFinder.Find(query.Name, query.InstanceId, query.Path);
            if (go == null)
            {
                return new ResolvedUiTarget
                {
                    System = "ugui",
                    Exists = false,
                    Query = query,
                    Error = allowMissing ? null : CreateNotFoundError(query)
                };
            }

            var component = ResolveUGuiComponent(go);
            return new ResolvedUiTarget
            {
                System = "ugui",
                Exists = true,
                Query = query,
                GameObject = go,
                Component = component,
                Path = GameObjectFinder.GetCachedPath(go)
            };
        }

        private static ResolvedUiTarget ResolveUitkTarget(UiTargetQuery query, bool allowMissing)
        {
            UIDocument document;
            var documentError = TryResolveDocument(query, out document);
            if (documentError != null)
            {
                return new ResolvedUiTarget
                {
                    System = "uitk",
                    Exists = false,
                    Query = query,
                    Error = documentError
                };
            }

            if (document == null)
            {
                return new ResolvedUiTarget
                {
                    System = "uitk",
                    Exists = false,
                    Query = query,
                    Error = allowMissing ? null : CreateNotFoundError(query)
                };
            }

            var root = document.rootVisualElement;
            if (root == null)
            {
                return new ResolvedUiTarget
                {
                    System = "uitk",
                    Exists = false,
                    Query = query,
                    Document = document,
                    Path = GameObjectFinder.GetCachedPath(document.gameObject),
                    Error = allowMissing ? null : new { error = $"UIDocument '{document.gameObject.name}' has no active rootVisualElement." }
                };
            }

            var element = FindVisualElementByName(root, query.ElementName);
            if (element == null)
            {
                return new ResolvedUiTarget
                {
                    System = "uitk",
                    Exists = false,
                    Query = query,
                    Document = document,
                    Path = GameObjectFinder.GetCachedPath(document.gameObject),
                    Error = allowMissing ? null : CreateNotFoundError(query)
                };
            }

            return new ResolvedUiTarget
            {
                System = "uitk",
                Exists = true,
                Query = query,
                Document = document,
                Element = element,
                Path = GameObjectFinder.GetCachedPath(document.gameObject),
                ElementPath = BuildVisualElementPath(element)
            };
        }

        private static object TryResolveDocument(UiTargetQuery query, out UIDocument document)
        {
            document = null;

            if (!string.IsNullOrEmpty(query.DocumentName) || query.DocumentInstanceId != 0 || !string.IsNullOrEmpty(query.DocumentPath))
            {
                var go = GameObjectFinder.Find(query.DocumentName, query.DocumentInstanceId, query.DocumentPath);
                if (go == null)
                    return null;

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
            {
                return new
                {
                    error = "Multiple UIDocuments found. Provide documentName, documentInstanceId, or documentPath."
                };
            }

            document = documents.FirstOrDefault();
            return null;
        }

        private static Component ResolveUGuiComponent(GameObject go)
        {
            CacheTmpTypes();

            return (Component)go.GetComponent<UGuiButton>()
                   ?? go.GetComponent<UGuiInputField>()
                   ?? GetComponentByType(go, _tmpInputFieldType)
                   ?? go.GetComponent<UGuiToggle>()
                   ?? go.GetComponent<UGuiSlider>()
                   ?? go.GetComponent<UGuiScrollbar>()
                   ?? go.GetComponent<UGuiDropdown>()
                   ?? GetComponentByType(go, _tmpDropdownType)
                   ?? go.GetComponent<UGuiScrollRect>()
                   ?? go.GetComponent<Text>()
                   ?? GetComponentByType(go, _tmpTextType)
                   ?? go.GetComponent<Graphic>();
        }

        private static UiElementState ReadState(ResolvedUiTarget resolved)
        {
            if (resolved == null || !resolved.Exists)
            {
                return new UiElementState
                {
                    Success = true,
                    System = resolved != null ? resolved.System : "auto",
                    Exists = false
                };
            }

            return resolved.System == "uitk" ? ReadUitkState(resolved) : ReadUGuiState(resolved);
        }

        private static UiElementState ReadUGuiState(ResolvedUiTarget resolved)
        {
            var go = resolved.GameObject;
            var component = resolved.Component;
            var selectable = component as UGuiSelectable ?? go.GetComponent<UGuiSelectable>();
            var interactable = false;

            if (selectable != null)
                interactable = selectable.IsInteractable();
            else if (component is UGuiScrollRect scrollRect)
                interactable = scrollRect.enabled && IsCanvasGroupInteractable(go) && go.activeInHierarchy;

            return new UiElementState
            {
                Success = true,
                System = "ugui",
                Exists = true,
                Visible = IsUGuiVisible(go),
                Enabled = IsUGuiEnabled(go, component),
                Interactable = interactable,
                Text = ReadUGuiText(go, component),
                Value = ReadUGuiValue(component),
                ElementType = component != null ? component.GetType().Name : "GameObject",
                Name = go.name,
                InstanceId = go.GetInstanceID(),
                Path = resolved.Path
            };
        }

        private static UiElementState ReadUitkState(ResolvedUiTarget resolved)
        {
            var element = resolved.Element;
            var visible = IsUitkVisible(element);

            return new UiElementState
            {
                Success = true,
                System = "uitk",
                Exists = true,
                Visible = visible,
                Enabled = element.enabledInHierarchy,
                Interactable = visible && element.enabledInHierarchy && element.pickingMode != PickingMode.Ignore,
                Text = ReadUitkText(element),
                Value = ReadUitkValue(element),
                ElementType = element.GetType().Name,
                DocumentName = resolved.Document.gameObject.name,
                DocumentInstanceId = resolved.Document.gameObject.GetInstanceID(),
                DocumentPath = resolved.Path,
                ElementName = string.IsNullOrEmpty(element.name) ? null : element.name,
                ElementPath = resolved.ElementPath
            };
        }

        private static object CreateNotFoundError(UiTargetQuery query)
        {
            if (!string.IsNullOrEmpty(query.ElementName) || !string.IsNullOrEmpty(query.DocumentName) ||
                query.DocumentInstanceId != 0 || !string.IsNullOrEmpty(query.DocumentPath))
            {
                var documentIdentifier = query.DocumentInstanceId != 0
                    ? $"documentInstanceId {query.DocumentInstanceId}"
                    : !string.IsNullOrEmpty(query.DocumentPath)
                        ? $"documentPath '{query.DocumentPath}'"
                        : !string.IsNullOrEmpty(query.DocumentName)
                            ? $"documentName '{query.DocumentName}'"
                            : "the only UIDocument in scene";

                return new
                {
                    error = $"UI Toolkit element not found: elementName '{query.ElementName}' in {documentIdentifier}"
                };
            }

            var identifier = query.InstanceId != 0
                ? $"instanceId {query.InstanceId}"
                : !string.IsNullOrEmpty(query.Path)
                    ? $"path '{query.Path}'"
                    : $"name '{query.Name}'";

            return new { error = $"UGUI element not found: {identifier}" };
        }

        private static object ApplyInteraction(ResolvedUiTarget resolved, string action, string text, string value, int? index)
        {
            var normalizedAction = NormalizeAction(action);
            if (normalizedAction == null)
                return new { error = $"Unsupported action: {action}" };

            return resolved.System == "uitk"
                ? ApplyUitkInteraction(resolved.Element, normalizedAction, text, value, index)
                : ApplyUGuiInteraction(resolved.GameObject, resolved.Component, normalizedAction, text, value, index);
        }

        private static object ApplyUGuiInteraction(GameObject go, Component component, string action, string text, string value, int? index)
        {
            CacheTmpTypes();

            if (action == "click")
            {
                var button = component as UGuiButton;
                if (button == null)
                    return new { error = $"Action '{action}' is only supported on Button for UGUI." };

                button.onClick.Invoke();
                return null;
            }

            if (action == "set_text")
            {
                var nextText = text ?? value;
                if (nextText == null)
                    return new { error = "set_text requires text or value." };

                if (component is UGuiInputField inputField)
                {
                    inputField.text = nextText;
                    return null;
                }

                if (IsInstanceOfType(component, _tmpInputFieldType))
                {
                    _tmpInputFieldType.GetProperty("text")?.SetValue(component, nextText);
                    return null;
                }

                if (component is Text textComponent)
                {
                    textComponent.text = nextText;
                    return null;
                }

                if (IsInstanceOfType(component, _tmpTextType))
                {
                    _tmpTextType.GetProperty("text")?.SetValue(component, nextText);
                    return null;
                }

                return new { error = $"Action '{action}' is not supported on {GetComponentName(component)}." };
            }

            if (action == "set_value")
            {
                if (component is UGuiToggle toggle)
                {
                    if (!TryParseBool(value ?? text, out var boolValue))
                        return new { error = "Toggle set_value requires a boolean-compatible value." };
                    toggle.isOn = boolValue;
                    return null;
                }

                if (component is UGuiSlider slider)
                {
                    if (!TryParseFloat(value ?? text, out var sliderValue))
                        return new { error = "Slider set_value requires a numeric value." };
                    slider.value = sliderValue;
                    return null;
                }

                if (component is UGuiScrollbar scrollbar)
                {
                    if (!TryParseFloat(value ?? text, out var scrollbarValue))
                        return new { error = "Scrollbar set_value requires a numeric value." };
                    scrollbar.value = scrollbarValue;
                    return null;
                }

                if (component is UGuiInputField inputField)
                {
                    inputField.text = value ?? text ?? string.Empty;
                    return null;
                }

                if (IsInstanceOfType(component, _tmpInputFieldType))
                {
                    _tmpInputFieldType.GetProperty("text")?.SetValue(component, value ?? text ?? string.Empty);
                    return null;
                }

                if (component is UGuiDropdown dropdown)
                    return TryApplyDropdownValue(dropdown, value ?? text, index);

                if (IsInstanceOfType(component, _tmpDropdownType))
                    return TryApplyTmpDropdownValue(component, value ?? text, index);

                return new { error = $"Action '{action}' is not supported on {GetComponentName(component)}." };
            }

            if (action == "set_index")
            {
                if (!index.HasValue)
                    return new { error = "set_index requires index." };

                if (component is UGuiDropdown dropdown)
                {
                    if (index.Value < 0 || index.Value >= dropdown.options.Count)
                        return new { error = $"Dropdown index out of range: {index.Value}" };
                    dropdown.value = index.Value;
                    dropdown.RefreshShownValue();
                    return null;
                }

                if (IsInstanceOfType(component, _tmpDropdownType))
                    return TryApplyTmpDropdownValue(component, null, index);

                return new { error = $"Action '{action}' is only supported on Dropdown for UGUI." };
            }

            return new { error = $"Unsupported action: {action}" };
        }

        private static object ApplyUitkInteraction(VisualElement element, string action, string text, string value, int? index)
        {
            if (action == "click")
            {
                var button = element as UitkButton;
                if (button == null)
                    return new { error = $"Action '{action}' is only supported on Button for UI Toolkit." };

                using (var clickEvent = ClickEvent.GetPooled())
                {
                    clickEvent.target = button;
                    button.SendEvent(clickEvent);
                }
                return null;
            }

            if (action == "set_text")
            {
                var nextText = text ?? value;
                if (nextText == null)
                    return new { error = "set_text requires text or value." };

                if (element is UitkTextField textField)
                {
                    textField.value = nextText;
                    return null;
                }

                if (element is TextElement textElement)
                {
                    textElement.text = nextText;
                    return null;
                }

                return new { error = $"Action '{action}' is not supported on {element.GetType().Name}." };
            }

            if (action == "set_value")
            {
                var raw = value ?? text;

                if (element is UitkToggle toggle)
                {
                    if (!TryParseBool(raw, out var boolValue))
                        return new { error = "Toggle set_value requires a boolean-compatible value." };
                    toggle.value = boolValue;
                    return null;
                }

                if (element is UitkSlider slider)
                {
                    if (!TryParseFloat(raw, out var sliderValue))
                        return new { error = "Slider set_value requires a numeric value." };
                    slider.value = sliderValue;
                    return null;
                }

                if (element is UitkSliderInt sliderInt)
                {
                    if (!TryParseInt(raw, out var sliderIntValue))
                        return new { error = "SliderInt set_value requires an integer value." };
                    sliderInt.value = sliderIntValue;
                    return null;
                }

                if (element is UitkTextField textField)
                {
                    textField.value = raw ?? string.Empty;
                    return null;
                }

                if (element is UitkDropdownField dropdownField)
                    return TryApplyDropdownFieldValue(dropdownField, raw, index);

                return new { error = $"Action '{action}' is not supported on {element.GetType().Name}." };
            }

            if (action == "set_index")
            {
                var dropdownField = element as UitkDropdownField;
                if (dropdownField == null)
                    return new { error = $"Action '{action}' is only supported on DropdownField for UI Toolkit." };
                return TryApplyDropdownFieldValue(dropdownField, null, index);
            }

            return new { error = $"Unsupported action: {action}" };
        }

        private static object TryApplyDropdownValue(UGuiDropdown dropdown, string rawValue, int? index)
        {
            var targetIndex = -1;

            if (index.HasValue)
            {
                targetIndex = index.Value;
            }
            else if (TryParseInt(rawValue, out var parsedIndex))
            {
                targetIndex = parsedIndex;
            }
            else if (!string.IsNullOrEmpty(rawValue))
            {
                targetIndex = dropdown.options.FindIndex(option => string.Equals(option.text, rawValue, StringComparison.Ordinal));
            }

            if (targetIndex < 0 || targetIndex >= dropdown.options.Count)
                return new { error = $"Dropdown option not found or out of range: {rawValue ?? index?.ToString()}" };

            dropdown.value = targetIndex;
            dropdown.RefreshShownValue();
            return null;
        }

        private static object TryApplyTmpDropdownValue(Component component, string rawValue, int? index)
        {
            var options = _tmpDropdownType.GetProperty("options")?.GetValue(component) as System.Collections.IList;
            if (options == null)
                return new { error = "TMP_Dropdown options are not available." };

            var targetIndex = -1;
            if (index.HasValue)
            {
                targetIndex = index.Value;
            }
            else if (TryParseInt(rawValue, out var parsedIndex))
            {
                targetIndex = parsedIndex;
            }
            else if (!string.IsNullOrEmpty(rawValue))
            {
                for (var i = 0; i < options.Count; i++)
                {
                    var optionText = options[i]?.GetType().GetProperty("text")?.GetValue(options[i])?.ToString();
                    if (string.Equals(optionText, rawValue, StringComparison.Ordinal))
                    {
                        targetIndex = i;
                        break;
                    }
                }
            }

            if (targetIndex < 0 || targetIndex >= options.Count)
                return new { error = $"TMP_Dropdown option not found or out of range: {rawValue ?? index?.ToString()}" };

            _tmpDropdownType.GetProperty("value")?.SetValue(component, targetIndex);
            _tmpDropdownType.GetMethod("RefreshShownValue", BindingFlags.Public | BindingFlags.Instance)?.Invoke(component, null);
            return null;
        }

        private static object TryApplyDropdownFieldValue(UitkDropdownField dropdownField, string rawValue, int? index)
        {
            string nextValue = null;

            if (index.HasValue)
            {
                if (index.Value < 0 || index.Value >= dropdownField.choices.Count)
                    return new { error = $"DropdownField index out of range: {index.Value}" };
                nextValue = dropdownField.choices[index.Value];
            }
            else if (!string.IsNullOrEmpty(rawValue))
            {
                if (TryParseInt(rawValue, out var parsedIndex))
                {
                    if (parsedIndex < 0 || parsedIndex >= dropdownField.choices.Count)
                        return new { error = $"DropdownField index out of range: {parsedIndex}" };
                    nextValue = dropdownField.choices[parsedIndex];
                }
                else if (dropdownField.choices.Contains(rawValue))
                {
                    nextValue = rawValue;
                }
            }

            if (nextValue == null)
                return new { error = $"DropdownField option not found: {rawValue ?? index?.ToString()}" };

            dropdownField.value = nextValue;
            return null;
        }

        private static WaitEvaluation EvaluateCondition(UiTargetQuery query, string condition, string textEquals, string valueEquals)
        {
            var resolved = ResolveTarget(query, allowMissing: true);
            if (resolved.Error != null)
                return new WaitEvaluation { Error = resolved.Error };

            var state = ReadState(resolved);
            var matched = false;

            if (condition == "exists")
                matched = state.Exists;
            else if (condition == "visible")
                matched = state.Exists && state.Visible;
            else if (condition == "enabled")
                matched = state.Exists && state.Enabled;
            else if (condition == "interactable")
                matched = state.Exists && state.Interactable;
            else if (condition == "text_equals")
                matched = state.Exists && string.Equals(state.Text ?? string.Empty, textEquals ?? string.Empty, StringComparison.Ordinal);
            else if (condition == "value_equals")
                matched = state.Exists && string.Equals(ConvertValueToString(state.Value), valueEquals ?? string.Empty, StringComparison.Ordinal);

            return new WaitEvaluation
            {
                State = state,
                Matched = matched
            };
        }

        private static void UpdateWaitJobs()
        {
            if (WaitJobs.Count == 0)
                return;

            var now = EditorApplication.timeSinceStartup;
            var finishedKeys = new List<string>();

            foreach (var pair in WaitJobs)
            {
                var job = pair.Value;
                if (job == null)
                {
                    finishedKeys.Add(pair.Key);
                    continue;
                }

                if (job.Status == "completed" || job.Status == "timeout" || job.Status == "failed")
                {
                    if (now - job.LastUpdatedAt > CompletedJobRetention.TotalSeconds)
                        finishedKeys.Add(pair.Key);
                    continue;
                }

                if (now < job.NextPollAt)
                    continue;

                var evaluation = EvaluateCondition(job.Query, job.Condition, job.TextEquals, job.ValueEquals);
                job.LastUpdatedAt = now;
                job.LastState = evaluation.State;

                if (evaluation.Error != null)
                {
                    job.Status = "failed";
                    job.Error = ExtractErrorText(evaluation.Error);
                    continue;
                }

                if (evaluation.Matched)
                {
                    job.Status = "completed";
                    continue;
                }

                if (now - job.CreatedAt >= job.TimeoutSeconds)
                {
                    job.Status = "timeout";
                    continue;
                }

                job.NextPollAt = now + (job.PollIntervalMs / 1000.0);
            }

            foreach (var key in finishedKeys)
                WaitJobs.Remove(key);
        }

        private static void CleanupExpiredJobs()
        {
            if (WaitJobs.Count == 0)
                return;

            var now = EditorApplication.timeSinceStartup;
            var expiredKeys = WaitJobs
                .Where(pair =>
                {
                    var job = pair.Value;
                    return job == null ||
                           ((job.Status == "completed" || job.Status == "timeout" || job.Status == "failed") &&
                            now - job.LastUpdatedAt > CompletedJobRetention.TotalSeconds);
                })
                .Select(pair => pair.Key)
                .ToList();

            foreach (var key in expiredKeys)
                WaitJobs.Remove(key);
        }

        private static string NormalizeSystem(string system)
        {
            var raw = string.IsNullOrWhiteSpace(system) ? "auto" : system.Trim().ToLowerInvariant();
            return raw == "auto" || raw == "ugui" || raw == "uitk" ? raw : null;
        }

        private static string NormalizeAction(string action)
        {
            if (string.IsNullOrWhiteSpace(action))
                return null;

            var normalized = action.Trim().ToLowerInvariant();
            return normalized == "click" || normalized == "set_text" || normalized == "set_value" || normalized == "set_index"
                ? normalized
                : null;
        }

        private static string NormalizeCondition(string condition)
        {
            if (string.IsNullOrWhiteSpace(condition))
                return "exists";

            var normalized = condition.Trim().ToLowerInvariant();
            return normalized == "exists" || normalized == "visible" || normalized == "enabled" ||
                   normalized == "interactable" || normalized == "text_equals" || normalized == "value_equals"
                ? normalized
                : null;
        }

        private static object CreateStateResponse(UiElementState state, string action = null)
        {
            return new
            {
                success = state.Success,
                action,
                system = state.System,
                exists = state.Exists,
                visible = state.Visible,
                enabled = state.Enabled,
                interactable = state.Interactable,
                text = state.Text,
                value = state.Value,
                elementType = state.ElementType,
                name = state.Name,
                instanceId = state.InstanceId,
                path = state.Path,
                documentName = state.DocumentName,
                documentInstanceId = state.DocumentInstanceId,
                documentPath = state.DocumentPath,
                elementName = state.ElementName,
                elementPath = state.ElementPath
            };
        }

        private static object CreateImmediateWaitResponse(string condition, float timeoutSeconds, int pollIntervalMs, UiElementState state)
        {
            return new
            {
                success = true,
                jobId = (string)null,
                status = "completed",
                condition,
                matched = true,
                timedOut = false,
                elapsedSeconds = 0d,
                timeoutSeconds,
                pollIntervalMs,
                system = state.System,
                exists = state.Exists,
                visible = state.Visible,
                enabled = state.Enabled,
                interactable = state.Interactable,
                text = state.Text,
                value = state.Value,
                elementType = state.ElementType,
                name = state.Name,
                instanceId = state.InstanceId,
                path = state.Path,
                documentName = state.DocumentName,
                documentInstanceId = state.DocumentInstanceId,
                documentPath = state.DocumentPath,
                elementName = state.ElementName,
                elementPath = state.ElementPath
            };
        }

        private static object CreateWaitJobResponse(UiWaitJob job)
        {
            var state = job.LastState ?? new UiElementState { Success = true, Exists = false, System = job.Query.System };
            var now = EditorApplication.timeSinceStartup;

            return new
            {
                success = true,
                jobId = job.JobId,
                status = job.Status,
                condition = job.Condition,
                matched = job.Status == "completed",
                timedOut = job.Status == "timeout",
                elapsedSeconds = Math.Max(0d, now - job.CreatedAt),
                timeoutSeconds = job.TimeoutSeconds,
                pollIntervalMs = job.PollIntervalMs,
                system = state.System,
                exists = state.Exists,
                visible = state.Visible,
                enabled = state.Enabled,
                interactable = state.Interactable,
                text = state.Text,
                value = state.Value,
                elementType = state.ElementType,
                name = state.Name,
                instanceId = state.InstanceId,
                path = state.Path,
                documentName = state.DocumentName,
                documentInstanceId = state.DocumentInstanceId,
                documentPath = state.DocumentPath,
                elementName = state.ElementName,
                elementPath = state.ElementPath
            };
        }

        private static string ReadUGuiText(GameObject go, Component component)
        {
            CacheTmpTypes();

            if (component is UGuiInputField inputField)
                return inputField.text;
            if (IsInstanceOfType(component, _tmpInputFieldType))
                return _tmpInputFieldType.GetProperty("text")?.GetValue(component)?.ToString();
            if (component is Text text)
                return text.text;
            if (IsInstanceOfType(component, _tmpTextType))
                return _tmpTextType.GetProperty("text")?.GetValue(component)?.ToString();
            if (component is UGuiDropdown dropdown)
                return dropdown.options.Count > dropdown.value && dropdown.value >= 0 ? dropdown.options[dropdown.value].text : null;

            if (IsInstanceOfType(component, _tmpDropdownType))
            {
                var options = _tmpDropdownType.GetProperty("options")?.GetValue(component) as System.Collections.IList;
                var dropdownValue = _tmpDropdownType.GetProperty("value")?.GetValue(component);
                if (options != null && dropdownValue is int optionIndex && optionIndex >= 0 && optionIndex < options.Count)
                    return options[optionIndex]?.GetType().GetProperty("text")?.GetValue(options[optionIndex])?.ToString();
            }

            if (component is UGuiButton)
            {
                var childText = go.GetComponentInChildren<Text>(includeInactive: true);
                if (childText != null)
                    return childText.text;

                var tmpText = GetComponentInChildrenByType(go, _tmpTextType);
                return tmpText != null ? _tmpTextType.GetProperty("text")?.GetValue(tmpText)?.ToString() : null;
            }

            return null;
        }

        private static object ReadUGuiValue(Component component)
        {
            CacheTmpTypes();

            if (component is UGuiInputField inputField)
                return inputField.text;
            if (IsInstanceOfType(component, _tmpInputFieldType))
                return _tmpInputFieldType.GetProperty("text")?.GetValue(component);
            if (component is UGuiToggle toggle)
                return toggle.isOn;
            if (component is UGuiSlider slider)
                return slider.value;
            if (component is UGuiScrollbar scrollbar)
                return scrollbar.value;
            if (component is UGuiDropdown dropdown)
                return dropdown.value;
            if (IsInstanceOfType(component, _tmpDropdownType))
                return _tmpDropdownType.GetProperty("value")?.GetValue(component);
            if (component is UGuiScrollRect scrollRect)
                return new { x = scrollRect.normalizedPosition.x, y = scrollRect.normalizedPosition.y };
            return null;
        }

        private static string ReadUitkText(VisualElement element)
        {
            if (element is UitkTextField textField)
                return textField.value;
            if (element is UitkDropdownField dropdownField)
                return dropdownField.value;
            if (element is TextElement textElement)
                return textElement.text;
            return null;
        }

        private static object ReadUitkValue(VisualElement element)
        {
            if (element is UitkTextField textField)
                return textField.value;
            if (element is UitkToggle toggle)
                return toggle.value;
            if (element is UitkSlider slider)
                return slider.value;
            if (element is UitkSliderInt sliderInt)
                return sliderInt.value;
            if (element is UitkDropdownField dropdownField)
                return dropdownField.value;
            if (element is UitkScrollView scrollView)
                return new { x = scrollView.scrollOffset.x, y = scrollView.scrollOffset.y };
            return null;
        }

        private static bool IsUGuiVisible(GameObject go)
        {
            if (go == null || !go.activeInHierarchy)
                return false;
            if (!IsCanvasGroupVisible(go))
                return false;

            var graphic = go.GetComponent<Graphic>();
            return graphic == null || graphic.enabled;
        }

        private static bool IsUGuiEnabled(GameObject go, Component component)
        {
            if (go == null)
                return false;
            if (component is Behaviour behaviour)
                return behaviour.enabled;
            return go.activeSelf;
        }

        private static bool IsCanvasGroupVisible(GameObject go)
        {
            if (go == null)
                return false;

            foreach (var group in go.GetComponentsInParent<CanvasGroup>(includeInactive: true))
            {
                if (group == null || !group.enabled)
                    continue;
                if (group.alpha <= 0f)
                    return false;
                if (group.ignoreParentGroups)
                    break;
            }

            return true;
        }

        private static bool IsCanvasGroupInteractable(GameObject go)
        {
            if (go == null)
                return false;

            foreach (var group in go.GetComponentsInParent<CanvasGroup>(includeInactive: true))
            {
                if (group == null || !group.enabled)
                    continue;
                if (!group.interactable || !group.blocksRaycasts)
                    return false;
                if (group.ignoreParentGroups)
                    break;
            }

            return true;
        }

        private static bool IsUitkVisible(VisualElement element)
        {
            if (element == null)
                return false;

            try
            {
                return element.visible &&
                       element.resolvedStyle.display != DisplayStyle.None &&
                       element.resolvedStyle.visibility != Visibility.Hidden &&
                       element.resolvedStyle.opacity > 0f;
            }
            catch
            {
                return element.visible;
            }
        }

        private static VisualElement FindVisualElementByName(VisualElement root, string elementName)
        {
            if (root == null || string.IsNullOrEmpty(elementName))
                return null;

            var exactMatch = root.Query<VisualElement>(name: elementName).First();
            return exactMatch ?? FindVisualElementByNameCaseInsensitive(root, elementName);
        }

        private static VisualElement FindVisualElementByNameCaseInsensitive(VisualElement current, string elementName)
        {
            if (current == null)
                return null;

            if (!string.IsNullOrEmpty(current.name) && current.name.Equals(elementName, StringComparison.OrdinalIgnoreCase))
                return current;

            for (var i = 0; i < current.childCount; i++)
            {
                var found = FindVisualElementByNameCaseInsensitive(current[i], elementName);
                if (found != null)
                    return found;
            }

            return null;
        }

        private static string BuildVisualElementPath(VisualElement element)
        {
            if (element == null)
                return null;

            var segments = new List<string>();
            for (var current = element; current != null; current = current.parent)
                segments.Add(!string.IsNullOrEmpty(current.name) ? current.name : current.GetType().Name);

            segments.Reverse();
            return string.Join("/", segments);
        }

        private static void CacheTmpTypes()
        {
            if (_tmpTypesCached)
                return;

            _tmpTypesCached = true;
            _tmpTextType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            _tmpInputFieldType = Type.GetType("TMPro.TMP_InputField, Unity.TextMeshPro");
            _tmpDropdownType = Type.GetType("TMPro.TMP_Dropdown, Unity.TextMeshPro");
        }

        private static Component GetComponentByType(GameObject go, Type type)
        {
            return go != null && type != null ? go.GetComponent(type) : null;
        }

        private static Component GetComponentInChildrenByType(GameObject go, Type type)
        {
            if (go == null || type == null)
                return null;

            foreach (var component in go.GetComponentsInChildren<Component>(includeInactive: true))
            {
                if (component != null && type.IsInstanceOfType(component))
                    return component;
            }

            return null;
        }

        private static bool IsInstanceOfType(Component component, Type type)
        {
            return component != null && type != null && type.IsInstanceOfType(component);
        }

        private static bool TryParseBool(string rawValue, out bool result)
        {
            if (bool.TryParse(rawValue, out result))
                return true;
            if (rawValue == "1")
            {
                result = true;
                return true;
            }
            if (rawValue == "0")
            {
                result = false;
                return true;
            }

            result = false;
            return false;
        }

        private static bool TryParseFloat(string rawValue, out float result)
        {
            return float.TryParse(rawValue, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out result) ||
                   float.TryParse(rawValue, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out result);
        }

        private static bool TryParseInt(string rawValue, out int result)
        {
            return int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out result) ||
                   int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.CurrentCulture, out result);
        }

        private static string ConvertValueToString(object value)
        {
            if (value == null)
                return null;
            if (value is string stringValue)
                return stringValue;
            if (value is bool boolValue)
                return boolValue ? "true" : "false";
            if (value is IFormattable formattable)
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            return value.ToString();
        }

        private static string ExtractErrorText(object errorObject)
        {
            return SkillResultHelper.TryGetError(errorObject, out var errorText)
                ? errorText
                : errorObject?.ToString() ?? "Unknown error";
        }

        private static string GetComponentName(Component component)
        {
            return component != null ? component.GetType().Name : "GameObject";
        }

        private sealed class UiTargetQuery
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

        private sealed class ResolvedUiTarget
        {
            public string System;
            public bool Exists;
            public UiTargetQuery Query;
            public GameObject GameObject;
            public Component Component;
            public UIDocument Document;
            public VisualElement Element;
            public string Path;
            public string ElementPath;
            public object Error;
        }

        private sealed class UiElementState
        {
            public bool Success;
            public string System;
            public bool Exists;
            public bool Visible;
            public bool Enabled;
            public bool Interactable;
            public string Text;
            public object Value;
            public string ElementType;
            public string Name;
            public int InstanceId;
            public string Path;
            public string DocumentName;
            public int DocumentInstanceId;
            public string DocumentPath;
            public string ElementName;
            public string ElementPath;
        }

        private sealed class WaitEvaluation
        {
            public UiElementState State;
            public bool Matched;
            public object Error;
        }

        private sealed class UiWaitJob
        {
            public string JobId;
            public UiTargetQuery Query;
            public string Condition;
            public string TextEquals;
            public string ValueEquals;
            public float TimeoutSeconds;
            public int PollIntervalMs;
            public double CreatedAt;
            public double LastUpdatedAt;
            public double NextPollAt;
            public string Status;
            public string Error;
            public UiElementState LastState;
        }
    }
}
