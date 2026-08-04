using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BoardGame.Client
{
    public sealed class CardDragHandler : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerClickHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
    {
        private RectTransform _rect;
        private Canvas _canvas;
        private CanvasGroup _sourceGroup;
        private Outline _outline;
        private Shadow _glow;
        private Action<bool> _onSelect;
        private Vector2 _basePosition;
        private GameObject _ghost;
        private RectTransform _ghostRect;
        private Vector2 _pendingPointerPosition;
        private bool _hasPendingPointerPosition;
        private bool _interactionEnabled;
        private bool _playable;
        private bool _selected;
        private bool _hovered;
        private bool _dragged;

        public void Initialize(
            Canvas canvas,
            Vector2 basePosition,
            bool interactionEnabled,
            bool playable,
            bool selected,
            Action<bool> onSelect)
        {
            _rect = GetComponent<RectTransform>();
            _canvas = canvas;
            _basePosition = basePosition;
            _interactionEnabled = interactionEnabled;
            _playable = playable;
            _selected = selected;
            _onSelect = onSelect;
            _sourceGroup = GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>();
            _outline = GetComponent<Outline>() ?? gameObject.AddComponent<Outline>();
            _outline.effectDistance = new Vector2(3, -3);
            _outline.useGraphicAlpha = false;
            _glow = gameObject.AddComponent<Shadow>();
            _glow.effectColor = new Color(UiFactory.Accent.r, UiFactory.Accent.g, UiFactory.Accent.b, 0.68f);
            _glow.effectDistance = new Vector2(7, -7);
            _glow.useGraphicAlpha = false;
            ApplyVisual();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            ApplyVisual();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_ghost != null)
            {
                return;
            }

            _hovered = false;
            ApplyVisual();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_dragged)
            {
                _dragged = false;
                return;
            }

            if (_interactionEnabled && eventData.button == PointerEventData.InputButton.Left)
            {
                _onSelect?.Invoke(true);
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!_interactionEnabled || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _dragged = true;
            _ghost = Instantiate(gameObject, _canvas.transform);
            _ghost.name = gameObject.name + "-DragGhost";
            var cloneHandler = _ghost.GetComponent<CardDragHandler>();
            if (cloneHandler != null)
            {
                cloneHandler.enabled = false;
            }

            var cloneLayout = _ghost.GetComponent<LayoutElement>();
            if (cloneLayout != null)
            {
                cloneLayout.ignoreLayout = true;
            }

            var cloneGroup = _ghost.GetComponent<CanvasGroup>() ?? _ghost.AddComponent<CanvasGroup>();
            cloneGroup.alpha = 1f;
            cloneGroup.blocksRaycasts = false;
            cloneGroup.interactable = false;
            _ghostRect = _ghost.GetComponent<RectTransform>();
            _ghostRect.anchorMin = _ghostRect.anchorMax = new Vector2(0.5f, 0.5f);
            _ghostRect.pivot = new Vector2(0.5f, 0.5f);
            _ghostRect.sizeDelta = _rect.rect.size;
            _ghostRect.rotation = Quaternion.identity;
            _ghostRect.localScale = Vector3.one * 1.08f;
            _ghostRect.position = eventData.position;
            _pendingPointerPosition = eventData.position;
            _hasPendingPointerPosition = true;
            _sourceGroup.alpha = 0.22f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_ghost == null)
            {
                return;
            }

            _pendingPointerPosition = eventData.position;
            _hasPendingPointerPosition = true;
        }

        private void LateUpdate()
        {
            if (_ghostRect == null || !_hasPendingPointerPosition)
            {
                return;
            }

            _ghostRect.position = _pendingPointerPosition;
            _hasPendingPointerPosition = false;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (_ghost == null)
            {
                return;
            }

            _sourceGroup.alpha = _playable ? 1f : 0.48f;
            StartCoroutine(ReturnGhost());
        }

        private IEnumerator ReturnGhost()
        {
            var ghostRect = _ghostRect;
            var start = ghostRect.position;
            var target = RectTransformUtility.WorldToScreenPoint(null, _rect.position);
            const float duration = 0.17f;
            var elapsed = 0f;
            while (elapsed < duration && _ghost != null)
            {
                elapsed += Time.unscaledDeltaTime;
                var progress = Mathf.Clamp01(elapsed / duration);
                progress = 1f - Mathf.Pow(1f - progress, 3f);
                ghostRect.position = Vector3.Lerp(start, target, progress);
                ghostRect.localScale = Vector3.Lerp(Vector3.one * 1.08f, Vector3.one, progress);
                yield return null;
            }

            if (_ghost != null)
            {
                Destroy(_ghost);
                _ghost = null;
                _ghostRect = null;
            }

            _selected = true;
            _hovered = false;
            ApplyVisual();
            _onSelect?.Invoke(false);
        }

        private void ApplyVisual()
        {
            if (_rect == null)
            {
                return;
            }

            var raised = _selected ? 22f : _hovered ? 16f : 0f;
            _rect.anchoredPosition = _basePosition + Vector2.up * raised;
            _rect.localScale = (_selected || _hovered) ? Vector3.one * 1.055f : Vector3.one;
            _outline.enabled = _selected || _hovered;
            _outline.effectColor = _selected ? UiFactory.Accent : new Color(1f, 0.97f, 0.76f, 1f);
            _glow.enabled = _selected || _hovered;
        }

        private void OnDisable()
        {
            if (_ghost != null)
            {
                Destroy(_ghost);
                _ghost = null;
                _ghostRect = null;
            }
        }
    }
}
