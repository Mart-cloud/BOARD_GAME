using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BoardGame.Client
{
    public sealed class BoardGameApp : MonoBehaviour
    {
        private static readonly string[] AvatarIds =
        {
            "snake", "crab", "horse", "donkey", "camel", "crocodile", "shark", "cat",
            "dog", "butterfly", "sheep", "cow", "elephant", "tiger", "zebra", "gorilla"
        };

        private static readonly string[] AvatarLabels =
        {
            "蛇", "螃蟹", "马", "驴", "骆驼", "鳄鱼", "鲨鱼", "猫",
            "狗", "蝴蝶", "羊", "牛", "大象", "老虎", "斑马", "猩猩"
        };

        private static readonly Dictionary<string, string> EventLabels = new()
        {
            ["match_started"] = "牌已发好，对局开始。",
            ["player_reconnected"] = "有玩家重新连接。",
            ["player_disconnected"] = "有玩家暂时离线。",
            ["turn_timed_out"] = "回合超时，服务器已自动摸牌。",
            ["uno_declared"] = "玩家已声明 UNO。",
            ["uno_challenge_opened"] = "有玩家未声明 UNO，可以质疑。",
            ["uno_challenge_succeeded"] = "质疑成功，未声明 UNO 的玩家补一张牌。",
            ["uno_challenge_failed"] = "质疑失败，质疑者补一张牌。",
            ["direction_reversed"] = "出牌方向已经反转。",
            ["player_skipped"] = "下一位玩家被跳过。",
            ["draw_penalty_started"] = "罚牌累计开始。",
            ["draw_penalty_stacked"] = "罚牌数量继续累加。",
            ["draw_penalty_taken"] = "当前玩家已摸取累计罚牌。",
            ["post_penalty_play_available"] = "摸完罚牌后可以出一张牌。",
            ["post_penalty_card_played"] = "玩家摸完罚牌后打出了一张牌。",
            ["post_penalty_play_declined"] = "玩家放弃直接出牌，进入普通摸牌。",
            ["drawn_card_playable"] = "新摸到的牌可以打出。",
            ["drawn_card_unplayable"] = "新摸到的牌不符合出牌要求。",
            ["drawn_card_played"] = "玩家打出了刚摸到的牌。",
            ["drawn_card_declined"] = "玩家结束了摸牌后的回合。",
            ["seat_changed"] = "座位已经调整。",
            ["end_vote_started"] = "有玩家发起了结束本局投票。",
            ["end_vote_approved"] = "一名玩家同意结束本局。",
            ["end_vote_rejected"] = "结束本局投票未通过。",
            ["end_vote_expired"] = "结束本局投票已超时。",
            ["match_ended_by_vote"] = "所有玩家同意，本局提前结束。",
            ["rematch_prepared"] = "新一局房间已经准备好。"
        };

        private BoardGameClient _client;
        private Canvas _canvas;
        private GameObject _homeView;
        private GameObject _roomView;
        private GameObject _gameView;
        private GameObject _connectGroup;
        private GameObject _lobbyGroup;
        private GameObject _colorDialog;
        private GameObject _settingsDialog;
        private GameObject _resultDialog;
        private RectTransform _homePanel;
        private RectTransform _roomPanel;
        private Text _connectionLabel;
        private Image _connectionDot;
        private Text _profileLabel;
        private InputField _serverInput;
        private InputField _nameInput;
        private Image _avatarPreview;
        private Text _avatarLabel;
        private InputField _roomCodeInput;
        private Text _maxPlayersLabel;
        private Text _roomCodeLabel;
        private Text _seatCountLabel;
        private Transform _seatList;
        private Text _roomHint;
        private Button _readyButton;
        private Text _readyButtonLabel;
        private Button _startButton;
        private Text _gameRoomCode;
        private Text _turnLabel;
        private Text _timerLabel;
        private Text _activeColorLabel;
        private Text _directionLabel;
        private Text _drawTitle;
        private Text _drawCountLabel;
        private Text _discardLabel;
        private Image _discardImage;
        private readonly List<Image> _discardHistoryImages = new();
        private readonly List<Text> _discardHistoryLabels = new();
        private readonly List<CardSnapshot> _discardHistoryCards = new();
        private Button _drawButton;
        private Button _passButton;
        private Button _playButton;
        private Button _settingsButton;
        private Slider _volumeSlider;
        private Text _volumeValue;
        private Text _endVoteStatus;
        private Text _endVoteCountdown;
        private Button _requestEndButton;
        private Button _approveEndButton;
        private Button _rejectEndButton;
        private Toggle _unoToggle;
        private RectTransform _opponents;
        private RectTransform _handContent;
        private RectTransform _effectsLayer;
        private Text _turnAnnouncement;
        private CanvasGroup _turnAnnouncementGroup;
        private Text _toastLabel;
        private Coroutine _toastRoutine;
        private Text _resultTitle;
        private Text _resultText;
        private Text _resultReadyState;
        private Button _resultLeaveButton;
        private Button _resultReadyButton;
        private Button _resultStartButton;
        private AudioSource _audioSource;
        private AudioClip _tapClip;
        private AudioClip _alertClip;
        private AudioClip _finishClip;
        private int _maxPlayers = 4;
        private int _avatarIndex;
        private readonly Dictionary<string, Sprite> _avatarSprites = new();
        private string _selectedCardId;
        private string _pendingWildCardId;
        private string _shownResultMatchId;
        private string _animationMatchId;
        private string _observedTopCardId;
        private CardSnapshot _observedTopCard;
        private long _observedTurnSequence;
        private long _observedShuffleCount;
        private Coroutine _turnAnnouncementRoutine;
        private readonly Dictionary<string, RectTransform> _playerPanelRects = new();
        private Vector2 _lastCanvasSize;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindFirstObjectByType<BoardGameApp>() != null)
            {
                return;
            }

            new GameObject("BoardGameApp", typeof(BoardGameApp));
        }

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            UiFactory.EnsureEventSystem();
            _client = gameObject.AddComponent<BoardGameClient>();
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.volume = 0.18f;
            _tapClip = CreateToneClip("Tap", 440f, 0.07f);
            _alertClip = CreateToneClip("Alert", 560f, 0.13f);
            _finishClip = CreateToneClip("Finish", 760f, 0.2f);
            AudioListener.volume = Mathf.Clamp01(PlayerPrefs.GetFloat("boardgame.volume", 0.7f));
            _avatarIndex = Array.IndexOf(AvatarIds, PlayerPrefs.GetString("boardgame.avatar", "cat"));
            if (_avatarIndex < 0)
            {
                _avatarIndex = Array.IndexOf(AvatarIds, "cat");
            }
            BuildUi();
            BindClient();
            ShowView(_homeView);
        }

        private void Update()
        {
            UpdateResponsiveLayout();
            UpdateTurnTimer();
            UpdateSettingsTimer();
        }

        private void BuildUi()
        {
            var canvasObject = UiFactory.Object(
                "BoardGameCanvas",
                transform,
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            _canvas = canvasObject.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 100;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var background = UiFactory.Panel("Background", canvasObject.transform, UiFactory.DeepGreen, false);
            UiFactory.Rect(background.gameObject, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            BuildHeader(background.transform);
            BuildHome(background.transform);
            BuildRoom(background.transform);
            BuildGame(background.transform);
            BuildColorDialog(background.transform);
            BuildSettingsDialog(background.transform);
            BuildResultDialog(background.transform);
            BuildToast(background.transform);
        }

        private void BuildHeader(Transform parent)
        {
            var header = UiFactory.Panel("Header", parent, new Color(0.035f, 0.12f, 0.105f, 0.98f), false);
            UiFactory.Rect(header.gameObject, new Vector2(0, 1), Vector2.one, new Vector2(0, -64), Vector2.zero);

            var brand = UiFactory.Label("Brand", header.transform, "好友牌局", 24, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.Rect(brand.gameObject, Vector2.zero, new Vector2(0.5f, 1), new Vector2(22, 0), Vector2.zero);

            _profileLabel = UiFactory.Label("Profile", header.transform, "访客", 16, UiFactory.Muted, TextAnchor.MiddleRight);
            UiFactory.Rect(_profileLabel.gameObject, new Vector2(0.5f, 0), new Vector2(1, 1), Vector2.zero, new Vector2(-150, 0));

            _connectionDot = UiFactory.Panel("ConnectionDot", header.transform, UiFactory.Danger).GetComponent<Image>();
            UiFactory.Rect(_connectionDot.gameObject, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-126, -5), new Vector2(-116, 5));
            _connectionLabel = UiFactory.Label("Connection", header.transform, "未连接", 14, UiFactory.Muted, TextAnchor.MiddleLeft);
            UiFactory.Rect(_connectionLabel.gameObject, new Vector2(1, 0), Vector2.one, new Vector2(-108, 0), new Vector2(-16, 0));
        }

        private void BuildHome(Transform parent)
        {
            _homeView = UiFactory.Object("HomeView", parent, typeof(RectTransform));
            UiFactory.Rect(_homeView, Vector2.zero, Vector2.one, new Vector2(0, 0), new Vector2(0, -64));
            var panel = UiFactory.Panel("HomePanel", _homeView.transform, new Color(0.055f, 0.20f, 0.17f, 0.98f));
            _homePanel = UiFactory.Rect(panel.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-280, -250), new Vector2(280, 250));

            var title = UiFactory.Label("Title", panel.transform, "好友牌局", 38, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(title.gameObject, new Vector2(0, 1), Vector2.one, new Vector2(24, -82), new Vector2(-24, -20));

            _connectGroup = UiFactory.Object("ConnectGroup", panel.transform, typeof(RectTransform));
            UiFactory.Rect(_connectGroup, Vector2.zero, Vector2.one, new Vector2(40, 32), new Vector2(-40, -96));
            AddFieldLabel(_connectGroup.transform, "服务器地址", 320);
            _serverInput = UiFactory.Input("ServerInput", _connectGroup.transform, "http://localhost:5080");
            Place(_serverInput.gameObject, 0, 260, 480, 50);
            _serverInput.text = PlayerPrefs.GetString("boardgame.server", "http://localhost:5080");
            AddFieldLabel(_connectGroup.transform, "昵称", 220);
            _nameInput = UiFactory.Input("NameInput", _connectGroup.transform, "输入昵称");
            Place(_nameInput.gameObject, 0, 160, 480, 50);
            _nameInput.text = PlayerPrefs.GetString("boardgame.name", "玩家");
            AddFieldLabel(_connectGroup.transform, "头像", 120);
            var avatarSelector = UiFactory.Panel("AvatarSelector", _connectGroup.transform, new Color(0.035f, 0.13f, 0.11f, 1f));
            Place(avatarSelector.gameObject, 0, 56, 480, 54);
            var previousAvatar = UiFactory.Button("PreviousAvatar", avatarSelector.transform, "‹", UiFactory.Line, UiFactory.Paper, 28);
            UiFactory.Rect(previousAvatar.gameObject, Vector2.zero, new Vector2(0, 1), Vector2.zero, new Vector2(54, 0));
            _avatarPreview = UiFactory.Panel("AvatarPreview", avatarSelector.transform, Color.white, false);
            UiFactory.Rect(_avatarPreview.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(68, -23), new Vector2(114, 23));
            _avatarPreview.preserveAspect = true;
            _avatarLabel = UiFactory.Label("AvatarLabel", avatarSelector.transform, string.Empty, 17, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_avatarLabel.gameObject, new Vector2(0, 0), Vector2.one, new Vector2(124, 0), new Vector2(-66, 0));
            var nextAvatar = UiFactory.Button("NextAvatar", avatarSelector.transform, "›", UiFactory.Line, UiFactory.Paper, 28);
            UiFactory.Rect(nextAvatar.gameObject, new Vector2(1, 0), Vector2.one, new Vector2(-54, 0), Vector2.zero);
            previousAvatar.onClick.AddListener(() => SetAvatarIndex(_avatarIndex - 1));
            nextAvatar.onClick.AddListener(() => SetAvatarIndex(_avatarIndex + 1));
            SetAvatarIndex(_avatarIndex);
            var connect = UiFactory.Button("ConnectButton", _connectGroup.transform, "进入牌局", UiFactory.Accent, UiFactory.Ink, 19);
            Place(connect.gameObject, 0, -14, 480, 54);
            connect.onClick.AddListener(Connect);

            _lobbyGroup = UiFactory.Object("LobbyGroup", panel.transform, typeof(RectTransform));
            UiFactory.Rect(_lobbyGroup, Vector2.zero, Vector2.one, new Vector2(40, 28), new Vector2(-40, -96));
            _lobbyGroup.SetActive(false);

            var createTitle = UiFactory.Label("CreateTitle", _lobbyGroup.transform, "创建房间", 20, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            Place(createTitle.gameObject, 0, 300, 480, 34);
            var stepper = UiFactory.Panel("PlayerStepper", _lobbyGroup.transform, new Color(0.035f, 0.13f, 0.11f, 1f));
            Place(stepper.gameObject, 0, 232, 480, 54);
            var minus = UiFactory.Button("Minus", stepper.transform, "−", UiFactory.Line, UiFactory.Paper, 26);
            UiFactory.Rect(minus.gameObject, Vector2.zero, new Vector2(0, 1), Vector2.zero, new Vector2(54, 0));
            _maxPlayersLabel = UiFactory.Label("Count", stepper.transform, "4 人", 18, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_maxPlayersLabel.gameObject, new Vector2(0, 0), Vector2.one, new Vector2(60, 0), new Vector2(-130, 0));
            var plus = UiFactory.Button("Plus", stepper.transform, "+", UiFactory.Line, UiFactory.Paper, 24);
            UiFactory.Rect(plus.gameObject, new Vector2(1, 0), Vector2.one, new Vector2(-124, 0), new Vector2(-70, 0));
            var create = UiFactory.Button("Create", stepper.transform, "创建", UiFactory.Accent, UiFactory.Ink, 17);
            UiFactory.Rect(create.gameObject, new Vector2(1, 0), Vector2.one, new Vector2(-116, 0), Vector2.zero);
            minus.onClick.AddListener(() => SetMaxPlayers(_maxPlayers - 1));
            plus.onClick.AddListener(() => SetMaxPlayers(_maxPlayers + 1));
            create.onClick.AddListener(() => _client.CreateRoom(_maxPlayers));

            var divider = UiFactory.Panel("Divider", _lobbyGroup.transform, UiFactory.Line, false);
            Place(divider.gameObject, 0, 200, 480, 1);
            var joinTitle = UiFactory.Label("JoinTitle", _lobbyGroup.transform, "加入房间", 20, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            Place(joinTitle.gameObject, 0, 148, 480, 34);
            _roomCodeInput = UiFactory.Input("RoomCode", _lobbyGroup.transform, "六位房间码", true);
            Place(_roomCodeInput.gameObject, 0, 78, 330, 54);
            var join = UiFactory.Button("Join", _lobbyGroup.transform, "加入", UiFactory.Accent, UiFactory.Ink, 17);
            Place(join.gameObject, 344, 78, 136, 54);
            join.onClick.AddListener(() => _client.JoinRoom(_roomCodeInput.text));
        }

        private void BuildRoom(Transform parent)
        {
            _roomView = UiFactory.Object("RoomView", parent, typeof(RectTransform));
            UiFactory.Rect(_roomView, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -64));
            var panel = UiFactory.Panel("RoomPanel", _roomView.transform, new Color(0.055f, 0.20f, 0.17f, 0.98f));
            _roomPanel = UiFactory.Rect(panel.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-390, -270), new Vector2(390, 270));

            var caption = UiFactory.Label("Caption", panel.transform, "等待室", 18, UiFactory.Muted, TextAnchor.MiddleLeft);
            UiFactory.Rect(caption.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(30, -64), new Vector2(230, -34));
            _roomCodeLabel = UiFactory.Label("RoomCode", panel.transform, "------", 32, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.Rect(_roomCodeLabel.gameObject, new Vector2(0, 1), new Vector2(0, 1), new Vector2(30, -115), new Vector2(310, -67));
            _seatCountLabel = UiFactory.Label("SeatCount", panel.transform, "0 / 4", 16, UiFactory.Muted, TextAnchor.MiddleRight);
            UiFactory.Rect(_seatCountLabel.gameObject, new Vector2(1, 1), Vector2.one, new Vector2(-200, -100), new Vector2(-30, -68));

            var seats = UiFactory.Object("Seats", panel.transform, typeof(RectTransform));
            UiFactory.Rect(seats, Vector2.zero, new Vector2(1, 0), new Vector2(30, 120), new Vector2(-30, 412));
            _seatList = seats.transform;

            _roomHint = UiFactory.Label("Hint", panel.transform, string.Empty, 15, UiFactory.Muted, TextAnchor.MiddleLeft);
            UiFactory.Rect(_roomHint.gameObject, new Vector2(0, 0), new Vector2(0.55f, 0), new Vector2(30, 76), new Vector2(0, 110));
            var leave = UiFactory.Button("Leave", panel.transform, "离开", UiFactory.Line, UiFactory.Paper, 17);
            UiFactory.Rect(leave.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-344, 30), new Vector2(-254, 78));
            _readyButton = UiFactory.Button("Ready", panel.transform, "准备", UiFactory.Accent, UiFactory.Ink, 17);
            _readyButtonLabel = _readyButton.GetComponentInChildren<Text>();
            UiFactory.Rect(_readyButton.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-244, 30), new Vector2(-132, 78));
            _startButton = UiFactory.Button("Start", panel.transform, "开始游戏", UiFactory.Accent, UiFactory.Ink, 17);
            UiFactory.Rect(_startButton.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-122, 30), new Vector2(-30, 78));
            leave.onClick.AddListener(() => _client.LeaveRoom());
            _startButton.onClick.AddListener(() => _client.StartMatch());
        }

        private void BuildGame(Transform parent)
        {
            _gameView = UiFactory.Object("GameView", parent, typeof(RectTransform));
            UiFactory.Rect(_gameView, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -64));

            _gameRoomCode = UiFactory.Label("RoomCode", _gameView.transform, "房间 ------", 15, UiFactory.Muted, TextAnchor.MiddleLeft);
            UiFactory.Rect(_gameRoomCode.gameObject, new Vector2(0, 1), new Vector2(0.35f, 1), new Vector2(18, -44), new Vector2(0, -10));
            _turnLabel = UiFactory.Label("Turn", _gameView.transform, "等待开始", 20, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_turnLabel.gameObject, new Vector2(0.3f, 1), new Vector2(0.7f, 1), new Vector2(0, -48), new Vector2(0, -8));
            _timerLabel = UiFactory.Label("Timer", _gameView.transform, "--", 20, UiFactory.Accent, TextAnchor.MiddleRight, FontStyle.Bold);
            UiFactory.Rect(_timerLabel.gameObject, new Vector2(0.7f, 1), Vector2.one, new Vector2(0, -46), new Vector2(-76, -8));
            _settingsButton = UiFactory.Button("Settings", _gameView.transform, "⚙", UiFactory.Ink, UiFactory.Paper, 20);
            UiFactory.Rect(_settingsButton.gameObject, Vector2.one, Vector2.one, new Vector2(-62, -48), new Vector2(-18, -8));
            _settingsButton.onClick.AddListener(() =>
            {
                RenderSettings(_client.Room);
                _settingsDialog.SetActive(true);
            });

            var opponentsObject = UiFactory.Object("Opponents", _gameView.transform, typeof(RectTransform));
            UiFactory.Rect(opponentsObject, Vector2.zero, Vector2.one, new Vector2(18, 244), new Vector2(-18, -54));
            _opponents = opponentsObject.GetComponent<RectTransform>();

            var table = UiFactory.Panel("Table", _gameView.transform, UiFactory.Felt);
            UiFactory.Rect(table.gameObject, new Vector2(0, 0), Vector2.one, new Vector2(18, 252), new Vector2(-18, -134));
            opponentsObject.transform.SetAsLastSibling();
            _directionLabel = UiFactory.Label("Direction", table.transform, "顺时针", 15, UiFactory.Muted, TextAnchor.MiddleCenter);
            UiFactory.Rect(_directionLabel.gameObject, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-90, -38), new Vector2(90, -8));

            _drawButton = UiFactory.Button("DrawPile", table.transform, string.Empty, UiFactory.Ink, UiFactory.Paper);
            UiFactory.Rect(_drawButton.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-132, -72), new Vector2(-32, 68));
            _drawTitle = UiFactory.Label("Title", _drawButton.transform, "UNO", 25, UiFactory.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_drawTitle.gameObject, new Vector2(0, 0.35f), Vector2.one, Vector2.zero, Vector2.zero);
            _drawCountLabel = UiFactory.Label("Count", _drawButton.transform, "108", 14, UiFactory.Muted, TextAnchor.LowerCenter);
            UiFactory.Rect(_drawCountLabel.gameObject, Vector2.zero, new Vector2(1, 0.38f), new Vector2(0, 8), Vector2.zero);
            _drawButton.onClick.AddListener(() =>
            {
                if (string.IsNullOrWhiteSpace(_client.Room?.game?.drawnCardId))
                {
                    _client.DrawCard();
                }
            });

            for (var historyIndex = 1; historyIndex >= 0; historyIndex--)
            {
                var history = UiFactory.Panel("DiscardHistory" + historyIndex, table.transform, UiFactory.Line).GetComponent<Image>();
                UiFactory.Rect(history.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(24 - historyIndex * 7, -66 + historyIndex * 5), new Vector2(124 - historyIndex * 7, 74 + historyIndex * 5));
                var historyLabel = UiFactory.Label("CardLabel", history.transform, string.Empty, 30, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
                UiFactory.Rect(historyLabel.gameObject, Vector2.zero, Vector2.one, new Vector2(5, 5), new Vector2(-5, -5));
                history.gameObject.SetActive(false);
                _discardHistoryImages.Add(history);
                _discardHistoryLabels.Add(historyLabel);
            }

            _discardImage = UiFactory.Panel("Discard", table.transform, UiFactory.Danger).GetComponent<Image>();
            UiFactory.Rect(_discardImage.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(32, -72), new Vector2(132, 68));
            _discardLabel = UiFactory.Label("CardLabel", _discardImage.transform, "0", 34, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_discardLabel.gameObject, Vector2.zero, Vector2.one, new Vector2(5, 5), new Vector2(-5, -5));
            _activeColorLabel = UiFactory.Label("ActiveColor", table.transform, "当前：红色", 15, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_activeColorLabel.gameObject, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-100, 12), new Vector2(100, 44));

            var handScroll = UiFactory.HorizontalScroll("Hand", _gameView.transform, out _handContent);
            UiFactory.Rect(handScroll.gameObject, new Vector2(0, 0), new Vector2(1, 0), new Vector2(12, 78), new Vector2(-12, 244));

            _unoToggle = UiFactory.Toggle("DeclareUno", _gameView.transform, "声明 UNO");
            UiFactory.Rect(_unoToggle.gameObject, new Vector2(0, 0), new Vector2(0, 0), new Vector2(18, 18), new Vector2(168, 60));
            var leave = UiFactory.Button("Leave", _gameView.transform, "离开", UiFactory.Line, UiFactory.Paper, 16);
            UiFactory.Rect(leave.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-356, 16), new Vector2(-276, 62));
            _passButton = UiFactory.Button("Pass", _gameView.transform, "过", UiFactory.Line, UiFactory.Paper, 17);
            UiFactory.Rect(_passButton.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-264, 16), new Vector2(-184, 62));
            _playButton = UiFactory.Button("Play", _gameView.transform, "出牌", UiFactory.Accent, UiFactory.Ink, 18);
            UiFactory.Rect(_playButton.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-172, 16), new Vector2(-18, 62));
            leave.onClick.AddListener(() => _client.LeaveRoom());
            _passButton.onClick.AddListener(() => _client.PassTurn());
            _playButton.onClick.AddListener(PlaySelectedCard);

            var effects = UiFactory.Object("GameEffects", _gameView.transform, typeof(RectTransform), typeof(CanvasGroup));
            _effectsLayer = UiFactory.Rect(effects, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var effectsGroup = effects.GetComponent<CanvasGroup>();
            effectsGroup.blocksRaycasts = false;
            effectsGroup.interactable = false;
            var announcementPanel = UiFactory.Panel("TurnAnnouncement", effects.transform, new Color(0.07f, 0.08f, 0.1f, 0.96f));
            UiFactory.Rect(announcementPanel.gameObject, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-250, -185), new Vector2(250, -115));
            _turnAnnouncementGroup = announcementPanel.gameObject.AddComponent<CanvasGroup>();
            _turnAnnouncementGroup.alpha = 0f;
            _turnAnnouncementGroup.blocksRaycasts = false;
            _turnAnnouncementGroup.interactable = false;
            _turnAnnouncement = UiFactory.Label("Text", announcementPanel.transform, string.Empty, 30, UiFactory.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(_turnAnnouncement.gameObject, Vector2.zero, Vector2.one, new Vector2(12, 8), new Vector2(-12, -8));
        }

        private void BuildColorDialog(Transform parent)
        {
            _colorDialog = UiFactory.Panel("ColorDialog", parent, new Color(0, 0, 0, 0.72f), false).gameObject;
            UiFactory.Rect(_colorDialog, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var panel = UiFactory.Panel("Panel", _colorDialog.transform, UiFactory.Ink);
            UiFactory.Rect(panel.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-250, -100), new Vector2(250, 100));
            var title = UiFactory.Label("Title", panel.transform, "选择颜色", 21, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(title.gameObject, new Vector2(0, 1), Vector2.one, new Vector2(12, -52), new Vector2(-12, -10));
            var colors = new[]
            {
                ("red", "红", UiFactory.Danger),
                ("yellow", "黄", UiFactory.Yellow),
                ("green", "绿", UiFactory.Green),
                ("blue", "蓝", UiFactory.Blue)
            };
            for (var index = 0; index < colors.Length; index++)
            {
                var option = colors[index];
                var button = UiFactory.Button("Color" + option.Item1, panel.transform, option.Item2, option.Item3, option.Item1 == "yellow" ? UiFactory.Ink : Color.white, 18);
                Place(button.gameObject, 18 + index * 118, 30, 106, 58);
                var color = option.Item1;
                button.onClick.AddListener(() => ConfirmWildColor(color));
            }
            _colorDialog.SetActive(false);
        }

        private void BuildSettingsDialog(Transform parent)
        {
            _settingsDialog = UiFactory.Panel("SettingsDialog", parent, new Color(0, 0, 0, 0.72f), false).gameObject;
            UiFactory.Rect(_settingsDialog, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var panel = UiFactory.Panel("Panel", _settingsDialog.transform, UiFactory.Ink);
            UiFactory.Rect(panel.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-260, -215), new Vector2(260, 215));

            var title = UiFactory.Label("Title", panel.transform, "对局设置", 26, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            Place(title.gameObject, 40, 365, 360, 45);
            var close = UiFactory.Button("Close", panel.transform, "×", UiFactory.Line, UiFactory.Paper, 22);
            Place(close.gameObject, 458, 370, 38, 38);
            close.onClick.AddListener(() => _settingsDialog.SetActive(false));

            var volumeLabel = UiFactory.Label("VolumeLabel", panel.transform, "游戏音量", 17, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            Place(volumeLabel.gameObject, 40, 318, 260, 30);
            _volumeValue = UiFactory.Label("VolumeValue", panel.transform, string.Empty, 15, UiFactory.Accent, TextAnchor.MiddleRight, FontStyle.Bold);
            Place(_volumeValue.gameObject, 350, 318, 130, 30);
            _volumeSlider = UiFactory.Slider("VolumeSlider", panel.transform, AudioListener.volume);
            Place(_volumeSlider.gameObject, 40, 270, 440, 34);
            _volumeSlider.onValueChanged.AddListener(SetGameVolume);
            SetGameVolume(_volumeSlider.value);

            var separator = UiFactory.Panel("Separator", panel.transform, UiFactory.Line, false);
            Place(separator.gameObject, 40, 244, 440, 1);
            var voteTitle = UiFactory.Label("VoteTitle", panel.transform, "提前结束", 17, UiFactory.Paper, TextAnchor.MiddleLeft, FontStyle.Bold);
            Place(voteTitle.gameObject, 40, 205, 260, 30);
            _endVoteCountdown = UiFactory.Label("VoteCountdown", panel.transform, string.Empty, 15, UiFactory.Accent, TextAnchor.MiddleRight, FontStyle.Bold);
            Place(_endVoteCountdown.gameObject, 350, 205, 130, 30);
            _endVoteStatus = UiFactory.Label("VoteStatus", panel.transform, "当前没有结束投票。", 14, UiFactory.Muted, TextAnchor.UpperLeft);
            Place(_endVoteStatus.gameObject, 40, 105, 440, 88);

            _requestEndButton = UiFactory.Button("RequestEnd", panel.transform, "请求结束本局", UiFactory.Line, UiFactory.Paper, 16);
            Place(_requestEndButton.gameObject, 40, 35, 440, 50);
            _requestEndButton.onClick.AddListener(() => _client.RequestEndMatch());
            _approveEndButton = UiFactory.Button("ApproveEnd", panel.transform, "同意结束", UiFactory.Accent, UiFactory.Ink, 16);
            Place(_approveEndButton.gameObject, 40, 35, 210, 50);
            _approveEndButton.onClick.AddListener(() => _client.VoteToEndMatch(true));
            _rejectEndButton = UiFactory.Button("RejectEnd", panel.transform, "拒绝", UiFactory.Line, UiFactory.Paper, 16);
            Place(_rejectEndButton.gameObject, 270, 35, 210, 50);
            _rejectEndButton.onClick.AddListener(() => _client.VoteToEndMatch(false));

            _settingsDialog.SetActive(false);
        }

        private void BuildResultDialog(Transform parent)
        {
            _resultDialog = UiFactory.Panel("ResultDialog", parent, new Color(0, 0, 0, 0.72f), false).gameObject;
            UiFactory.Rect(_resultDialog, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var panel = UiFactory.Panel("Panel", _resultDialog.transform, UiFactory.Paper);
            UiFactory.Rect(panel.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-260, -175), new Vector2(260, 175));
            _resultTitle = UiFactory.Label("Title", panel.transform, "本局结束", 30, UiFactory.Ink, TextAnchor.MiddleCenter, FontStyle.Bold);
            Place(_resultTitle.gameObject, 28, 244, 464, 56);
            _resultText = UiFactory.Label("Text", panel.transform, string.Empty, 17, UiFactory.DeepGreen, TextAnchor.MiddleCenter);
            Place(_resultText.gameObject, 40, 160, 440, 68);
            _resultReadyState = UiFactory.Label("ReadyState", panel.transform, "0 / 0 已准备", 15, UiFactory.DeepGreen, TextAnchor.MiddleCenter, FontStyle.Bold);
            Place(_resultReadyState.gameObject, 40, 112, 440, 32);
            _resultLeaveButton = UiFactory.Button("Leave", panel.transform, "退出房间", UiFactory.Line, UiFactory.Paper, 15);
            Place(_resultLeaveButton.gameObject, 34, 36, 140, 52);
            _resultReadyButton = UiFactory.Button("Ready", panel.transform, "准备", UiFactory.Accent, UiFactory.Ink, 16);
            Place(_resultReadyButton.gameObject, 190, 36, 140, 52);
            _resultStartButton = UiFactory.Button("Start", panel.transform, "开始游戏", UiFactory.DeepGreen, UiFactory.Paper, 15);
            Place(_resultStartButton.gameObject, 346, 36, 140, 52);
            _resultLeaveButton.onClick.AddListener(() => _client.LeaveRoom());
            _resultReadyButton.onClick.AddListener(() =>
            {
                var room = _client.Room;
                var me = room?.players?.FirstOrDefault(player => player.playerId == room.myPlayerId);
                if (me != null)
                {
                    _client.SetReady(!me.ready);
                }
            });
            _resultStartButton.onClick.AddListener(() => _client.StartMatch());
            _resultDialog.SetActive(false);
        }

        private void BuildToast(Transform parent)
        {
            var toast = UiFactory.Panel("Toast", parent, UiFactory.Ink);
            UiFactory.Rect(toast.gameObject, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-240, -118), new Vector2(240, -72));
            _toastLabel = UiFactory.Label("Label", toast.transform, string.Empty, 15, UiFactory.Paper, TextAnchor.MiddleCenter);
            UiFactory.Rect(_toastLabel.gameObject, Vector2.zero, Vector2.one, new Vector2(12, 4), new Vector2(-12, -4));
            toast.gameObject.SetActive(false);
        }

        private void BindClient()
        {
            _client.Authenticated += identity =>
            {
                _profileLabel.text = identity.name;
                var index = Array.IndexOf(AvatarIds, identity.avatarId);
                if (index >= 0)
                {
                    SetAvatarIndex(index);
                }
                _connectGroup.SetActive(false);
                _lobbyGroup.SetActive(true);
            };
            _client.ConnectionChanged += (online, text) =>
            {
                _connectionDot.color = online ? UiFactory.Green : UiFactory.Danger;
                _connectionLabel.text = text;
            };
            _client.RoomChanged += RenderRoom;
            _client.CommandFailed += (_, message) => ShowToast(string.IsNullOrWhiteSpace(message) ? "操作失败。" : message);
        }

        private void Connect()
        {
            if (string.IsNullOrWhiteSpace(_nameInput.text))
            {
                ShowToast("请输入昵称。");
                return;
            }

            _client.Authenticate(_serverInput.text, _nameInput.text, AvatarIds[_avatarIndex]);
        }

        private void RenderRoom(RoomSnapshot room, string[] events)
        {
            if (events != null)
            {
                foreach (var eventName in events)
                {
                    if (EventLabels.TryGetValue(eventName, out var label))
                    {
                        ShowToast(label);
                    }
                    PlayEventSound(eventName);
                }
            }

            if (room == null)
            {
                _selectedCardId = null;
                _settingsDialog.SetActive(false);
                _resultDialog.SetActive(false);
                ShowView(_homeView);
                return;
            }

            if (string.Equals(room.status, "waiting", StringComparison.OrdinalIgnoreCase))
            {
                _settingsDialog.SetActive(false);
                RenderWaitingRoom(room);
                ShowView(_roomView);
            }
            else
            {
                RenderGame(room);
                ShowView(_gameView);
                if (events != null &&
                    events.Contains("end_vote_started") &&
                    room.game?.endVote != null &&
                    !(room.game.endVote.approvedPlayerIds ?? Array.Empty<string>()).Contains(room.myPlayerId))
                {
                    _settingsDialog.SetActive(true);
                }
            }
        }

        private void RenderWaitingRoom(RoomSnapshot room)
        {
            _roomCodeLabel.text = room.code;
            _seatCountLabel.text = $"{room.players?.Length ?? 0} / {room.maxPlayers}";
            ClearChildren(_seatList);
            var me = room.players?.FirstOrDefault(player => player.playerId == room.myPlayerId);
            var mySeat = me?.seatIndex ?? 0;
            var crowded = room.maxPlayers > 6;
            var seatAreaWidth = ((RectTransform)_seatList).rect.width;
            var compact = seatAreaWidth < 520f;
            var seatWidth = room.maxPlayers <= 4
                ? Mathf.Clamp(seatAreaWidth * 0.36f, 118f, 210f)
                : room.maxPlayers <= 6
                    ? Mathf.Clamp(seatAreaWidth * 0.27f, 98f, 176f)
                    : Mathf.Clamp(seatAreaWidth * 0.19f, 78f, 140f);
            var seatHeight = room.maxPlayers <= 4 ? (compact ? 54f : 66f) : room.maxPlayers <= 6 ? (compact ? 48f : 58f) : (compact ? 44f : 52f);
            for (var index = 0; index < room.maxPlayers; index++)
            {
                var targetSeat = index;
                var relative = (targetSeat - mySeat + room.maxPlayers) % room.maxPlayers;
                var player = room.players?.FirstOrDefault(candidate => candidate.seatIndex == targetSeat);
                var row = UiFactory.Panel("Seat" + index, _seatList, player == null ? new Color(0.04f, 0.14f, 0.12f, 0.7f) : new Color(0.04f, 0.14f, 0.12f, 1f));
                PlaceRingPanel(row.GetComponent<RectTransform>(), relative, room.maxPlayers, seatWidth, seatHeight);
                var avatar = UiFactory.Panel("Avatar", row.transform, player == null ? UiFactory.Line : UiFactory.Accent);
                var avatarSize = crowded ? 28f : 32f;
                UiFactory.Rect(avatar.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(8, -avatarSize * 0.5f), new Vector2(8 + avatarSize, avatarSize * 0.5f));
                if (player == null)
                {
                    var initial = UiFactory.Label("Initial", avatar.transform, "+", 15, UiFactory.Paper, TextAnchor.MiddleCenter, FontStyle.Bold);
                    UiFactory.Rect(initial.gameObject, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                }
                else
                {
                    avatar.color = Color.white;
                    avatar.sprite = GetAvatarSprite(player.avatarId);
                    avatar.preserveAspect = true;
                }
                var name = player == null ? "空座位" : player.name + (player.playerId == room.myPlayerId ? "（我）" : string.Empty);
                var copyLeft = 14 + avatarSize;
                var nameLabel = UiFactory.Label("Name", row.transform, name, crowded ? 11 : 15, player == null ? UiFactory.Muted : UiFactory.Paper, TextAnchor.UpperLeft, player == null ? FontStyle.Italic : FontStyle.Bold);
                UiFactory.Rect(nameLabel.gameObject, new Vector2(0, 0), new Vector2(crowded ? 1 : 0.72f, 1), new Vector2(copyLeft, crowded ? 19 : 23), new Vector2(crowded ? -5 : 0, -4));
                var relation = UiFactory.Label("Relation", row.transform, SeatRelation(relative, room.maxPlayers, "clockwise"), crowded ? 9 : 12, UiFactory.Muted, TextAnchor.LowerLeft);
                UiFactory.Rect(relation.gameObject, new Vector2(0, 0), new Vector2(crowded ? 1 : 0.72f, 1), new Vector2(copyLeft, 4), new Vector2(crowded ? -5 : 0, crowded ? -24 : -31));
                var state = player == null ? "等待加入" : !player.connected ? "离线" : player.ready ? "已准备" : player.isHost ? "房主" : "未准备";
                if (!crowded)
                {
                    var stateLabel = UiFactory.Label("State", row.transform, state, 12, player != null && player.ready ? UiFactory.Accent : UiFactory.Muted, TextAnchor.MiddleRight);
                    UiFactory.Rect(stateLabel.gameObject, new Vector2(0.72f, 0), Vector2.one, Vector2.zero, new Vector2(-9, 0));
                }

                var canMove = me?.ready != true && player?.ready != true && targetSeat != mySeat;
                if (canMove)
                {
                    var button = row.gameObject.AddComponent<Button>();
                    button.targetGraphic = row;
                    button.onClick.AddListener(() => _client.ChangeSeat(targetSeat));
                }
            }

            var isHost = room.hostPlayerId == room.myPlayerId;
            var allReady = room.players != null && room.players.Length >= 2 && room.players.All(player => player.ready);
            _readyButton.gameObject.SetActive(true);
            _startButton.gameObject.SetActive(isHost);
            _readyButtonLabel.text = me != null && me.ready ? "取消准备" : "准备";
            _readyButton.onClick.RemoveAllListeners();
            _readyButton.onClick.AddListener(() => _client.SetReady(me == null || !me.ready));
            _startButton.interactable = allReady;
            _roomHint.text = room.players == null || room.players.Length < 2
                ? "至少需要两名玩家。"
                : allReady ? (isHost ? "所有玩家已准备。" : "等待房主开始。") : "等待玩家准备。";
        }

        private void RenderGame(RoomSnapshot room)
        {
            var game = room.game;
            if (game == null)
            {
                return;
            }

            var matchChanged = _animationMatchId != game.matchId;
            var topCardChanged = !matchChanged && _observedTopCardId != game.topCard?.id;
            var turnChanged = matchChanged || _observedTurnSequence != game.turnSequence;
            var shuffleChanged = !matchChanged && game.shuffleCount > _observedShuffleCount;
            if (matchChanged)
            {
                _discardHistoryCards.Clear();
                RenderDiscardHistory();
            }
            else if (topCardChanged && _observedTopCard != null)
            {
                _discardHistoryCards.Insert(0, _observedTopCard);
                if (_discardHistoryCards.Count > 2)
                {
                    _discardHistoryCards.RemoveAt(2);
                }
                RenderDiscardHistory();
            }

            _gameRoomCode.text = "房间 " + room.code;
            var myTurn = game.status == "playing" && game.currentPlayerId == room.myPlayerId;
            _turnLabel.text = game.status == "finished"
                ? "本局结束"
                : myTurn && game.pendingDrawCount > 0
                    ? "叠加罚牌或摸 " + game.pendingDrawCount + " 张"
                    : myTurn && game.mustPlayAfterPenalty
                        ? "出合法牌，或进行普通摸牌"
                        : myTurn && !string.IsNullOrWhiteSpace(game.drawnCardId)
                            ? "打出刚摸的牌，或结束回合"
                            : myTurn ? "你的回合：可出牌或摸牌" : game.currentPlayerName + " 的回合";
            _turnLabel.color = myTurn ? UiFactory.Accent : UiFactory.Paper;
            _directionLabel.text = game.pendingDrawCount > 0
                ? "累计罚牌 +" + game.pendingDrawCount
                : game.mustPlayAfterPenalty
                    ? "罚牌已结算：出牌或普通摸牌"
                    : !string.IsNullOrWhiteSpace(game.drawnCardId)
                        ? "只能打出刚摸到的牌"
                    : game.direction == "clockwise" ? "顺时针" : "逆时针";
            _activeColorLabel.text = "当前：" + ColorName(game.activeColor);
            _activeColorLabel.color = CardColor(game.activeColor);
            _drawTitle.text = !string.IsNullOrWhiteSpace(game.drawnCardId)
                ? "已摸"
                : game.pendingDrawCount > 0 ? "+" + game.pendingDrawCount : "UNO";
            _drawCountLabel.text = game.pendingDrawCount > 0
                ? "摸取罚牌"
                : !string.IsNullOrWhiteSpace(game.drawnCardId)
                    ? "选择出牌或过"
                    : game.mustPlayAfterPenalty ? "普通摸牌" : game.drawPileCount.ToString();
            _drawButton.interactable = myTurn && string.IsNullOrWhiteSpace(game.drawnCardId);
            _passButton.gameObject.SetActive(myTurn && !string.IsNullOrWhiteSpace(game.drawnCardId));
            _passButton.interactable = myTurn && !string.IsNullOrWhiteSpace(game.drawnCardId);
            _unoToggle.interactable = myTurn && (game.myHand?.Length ?? 0) == 2;
            if (!_unoToggle.interactable)
            {
                _unoToggle.isOn = false;
            }

            if (game.topCard != null)
            {
                _discardImage.color = CardColor(game.topCard.color);
                _discardLabel.text = CardLabel(game.topCard);
                _discardLabel.color = game.topCard.color == "yellow" ? UiFactory.Ink : Color.white;
            }

            RenderOpponents(room);
            RenderHand(room, myTurn);
            RenderSettings(room);
            _settingsButton.gameObject.SetActive(game.status == "playing");
            var selectedCard = game.myHand?.FirstOrDefault(card => card.id == _selectedCardId);
            _playButton.interactable = myTurn && selectedCard != null && IsPlayable(selectedCard, game);

            if (turnChanged && game.status == "playing")
            {
                ShowTurnAnnouncement(game.currentPlayerId == room.myPlayerId
                    ? "轮到你了"
                    : "轮到 " + game.currentPlayerName,
                    myTurn);
            }
            if (topCardChanged)
            {
                StartCoroutine(AnimatePlayedCard(game));
            }
            if (shuffleChanged)
            {
                StartCoroutine(AnimateShuffle(topCardChanged ? 0.24f : 0f));
            }
            _animationMatchId = game.matchId;
            _observedTopCardId = game.topCard?.id;
            _observedTopCard = game.topCard;
            _observedTurnSequence = game.turnSequence;
            _observedShuffleCount = game.shuffleCount;

            if (game.status == "finished")
            {
                RenderResultActions(room);
                if (_shownResultMatchId != game.matchId)
                {
                    _shownResultMatchId = game.matchId;
                    var winner = game.players?.FirstOrDefault(player => player.playerId == game.winnerId);
                    var won = game.winnerId == room.myPlayerId;
                    var endedByVote = game.endReason == "vote";
                    _resultTitle.text = endedByVote ? "本局提前结束" : won ? "你赢了" : (winner?.name ?? "玩家") + " 获胜";
                    _resultText.text = endedByVote
                        ? "所有玩家同意结束，本局没有获胜者。"
                        : won ? "手牌已经清空。" : "本局已经结束，请退出房间或准备下一局。";
                    _settingsDialog.SetActive(false);
                    _resultDialog.SetActive(true);
                }
            }
            else
            {
                _resultDialog.SetActive(false);
            }
        }

        private void RenderResultActions(RoomSnapshot room)
        {
            var players = room.players ?? Array.Empty<RoomPlayer>();
            var me = players.FirstOrDefault(player => player.playerId == room.myPlayerId);
            var readyCount = players.Count(player => player.ready);
            var allReady = players.Length >= 2 && players.All(player => player.ready);
            var isHost = room.hostPlayerId == room.myPlayerId;

            _resultReadyState.text = $"{readyCount} / {players.Length} 已准备";
            _resultReadyButton.GetComponentInChildren<Text>().text = me?.ready == true ? "取消准备" : "准备";
            _resultReadyButton.interactable = me != null;
            _resultStartButton.gameObject.SetActive(isHost);
            _resultStartButton.interactable = allReady;
            Place(_resultLeaveButton.gameObject, isHost ? 34 : 104, 36, 140, 52);
            Place(_resultReadyButton.gameObject, isHost ? 190 : 276, 36, 140, 52);
        }

        private void RenderOpponents(RoomSnapshot room)
        {
            ClearChildren(_opponents);
            _playerPanelRects.Clear();
            if (room.game?.players == null)
            {
                return;
            }

            var players = room.game.players.OrderBy(player => player.seatIndex).ToArray();
            var challengeTargets = new HashSet<string>(
                room.game.unoChallengeTargetPlayerIds ?? Array.Empty<string>());
            var myIndex = Array.FindIndex(players, player => player.playerId == room.myPlayerId);
            var crowded = players.Length > 6;
            var opponentAreaWidth = _opponents.rect.width;
            var compact = opponentAreaWidth < 600f;
            for (var index = 0; index < players.Length; index++)
            {
                var player = players[index];
                var relative = (index - myIndex + players.Length) % players.Length;
                var panel = UiFactory.Panel("Opponent", _opponents, player.isCurrent ? new Color(0.14f, 0.34f, 0.29f, 1f) : new Color(0.04f, 0.14f, 0.12f, 0.9f));
                var panelWidth = players.Length <= 4
                    ? Mathf.Clamp(opponentAreaWidth * 0.31f, 142f, 220f)
                    : players.Length <= 6
                        ? Mathf.Clamp(opponentAreaWidth * 0.25f, 116f, 190f)
                        : Mathf.Clamp(opponentAreaWidth * 0.18f, 86f, 160f);
                var panelHeight = players.Length <= 4 ? (compact ? 62f : 74f) : players.Length <= 6 ? (compact ? 54f : 66f) : (compact ? 48f : 60f);
                var panelRect = panel.GetComponent<RectTransform>();
                PlaceRingPanel(panelRect, relative, players.Length, panelWidth, panelHeight);
                _playerPanelRects[player.playerId] = panelRect;
                var isSelf = player.playerId == room.myPlayerId;
                var avatar = UiFactory.Panel("Avatar", panel.transform, Color.white, false);
                var avatarSize = Mathf.Min(panelHeight - 12f, crowded ? 42f : players.Length <= 4 ? 52f : 46f);
                UiFactory.Rect(avatar.gameObject, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(6, -avatarSize * 0.5f), new Vector2(6 + avatarSize, avatarSize * 0.5f));
                avatar.sprite = GetAvatarSprite(player.avatarId);
                avatar.preserveAspect = true;
                var copyLeft = 12 + avatarSize;
                var name = UiFactory.Label("Name", panel.transform, player.name + (isSelf ? "（我）" : string.Empty), crowded ? 11 : 14, player.connected ? UiFactory.Paper : UiFactory.Muted, TextAnchor.UpperLeft, FontStyle.Bold);
                UiFactory.Rect(name.gameObject, Vector2.zero, Vector2.one, new Vector2(copyLeft, crowded ? 20 : 26), new Vector2(-5, -4));
                var detail = SeatRelation(relative, players.Length, room.game.direction) + " · " + player.handCount + " 张";
                var count = UiFactory.Label("Cards", panel.transform, detail, crowded ? 9 : 12, player.isCurrent ? UiFactory.Accent : UiFactory.Muted, TextAnchor.LowerLeft);
                var canChallenge = !isSelf && challengeTargets.Contains(player.playerId) && room.game.status == "playing";
                UiFactory.Rect(count.gameObject, Vector2.zero, Vector2.one, new Vector2(copyLeft, 4), new Vector2(canChallenge ? -54 : -5, crowded ? -23 : -28));
                if (canChallenge)
                {
                    var challenge = UiFactory.Button("ChallengeUno", panel.transform, "质疑", UiFactory.Danger, Color.white, 12);
                    UiFactory.Rect(challenge.gameObject, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-56, 4), new Vector2(-4, 29));
                    var targetPlayerId = player.playerId;
                    challenge.onClick.AddListener(() => _client.ChallengeUno(targetPlayerId));
                }
            }
        }

        private void RenderHand(RoomSnapshot room, bool myTurn)
        {
            var hand = room.game?.myHand ?? Array.Empty<CardSnapshot>();
            if (!hand.Any(card => card.id == _selectedCardId))
            {
                _selectedCardId = null;
            }

            ClearChildren(_handContent);
            var layout = _handContent.GetComponent<HorizontalLayoutGroup>();
            if (layout != null)
            {
                layout.spacing = hand.Length > 9 ? -34f : hand.Length > 6 ? -24f : 8f;
                layout.childAlignment = TextAnchor.MiddleCenter;
            }

            var center = (hand.Length - 1) * 0.5f;
            var totalArc = Mathf.Min(32f, Mathf.Max(0f, (hand.Length - 1) * 4f));
            for (var index = 0; index < hand.Length; index++)
            {
                var card = hand[index];
                var playable = myTurn && IsPlayable(card, room.game);
                var slot = UiFactory.Object("CardSlot-" + card.id, _handContent, typeof(RectTransform));
                UiFactory.Layout(slot, 92, 134);
                var button = UiFactory.Button("Card-" + card.id, slot.transform, string.Empty, CardColor(card.color), card.color == "yellow" ? UiFactory.Ink : Color.white);
                var rect = button.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(92, 134);
                var normalized = center <= 0 ? 0 : (index - center) / center;
                var fanDrop = normalized * normalized * 13f;
                var angle = hand.Length <= 1 ? 0 : ((index / (float)(hand.Length - 1)) - 0.5f) * totalArc;
                var basePosition = new Vector2(0, -fanDrop);
                rect.anchoredPosition = basePosition;
                rect.localRotation = Quaternion.Euler(0, 0, -angle);
                var label = button.GetComponentInChildren<Text>();
                label.text = CardLabel(card);
                label.fontSize = card.kind == "number" ? 32 : 21;
                var canvasGroup = button.gameObject.AddComponent<CanvasGroup>();
                canvasGroup.alpha = playable ? 1f : 0.48f;
                button.interactable = myTurn;

                var cardId = card.id;
                var interaction = button.gameObject.AddComponent<CardDragHandler>();
                interaction.Initialize(
                    _canvas,
                    basePosition,
                    myTurn,
                    playable,
                    card.id == _selectedCardId,
                    toggle =>
                    {
                        _selectedCardId = toggle && _selectedCardId == cardId ? null : cardId;
                        RenderHand(room, myTurn);
                        var selected = room.game?.myHand?.FirstOrDefault(item => item.id == _selectedCardId);
                        _playButton.interactable = myTurn && selected != null && IsPlayable(selected, room.game);
                    });
                if (!myTurn)
                {
                    button.interactable = false;
                }
            }
        }

        private void PlaySelectedCard()
        {
            var game = _client.Room?.game;
            var card = game?.myHand?.FirstOrDefault(item => item.id == _selectedCardId);
            if (card == null)
            {
                return;
            }

            if (card.kind == "wild" || card.kind == "wildDrawFour")
            {
                _pendingWildCardId = card.id;
                _colorDialog.SetActive(true);
                return;
            }

            _client.PlayCard(card.id, null, _unoToggle.isOn);
            _selectedCardId = null;
            _unoToggle.isOn = false;
        }

        private void ConfirmWildColor(string color)
        {
            _colorDialog.SetActive(false);
            _client.PlayCard(_pendingWildCardId, color, _unoToggle.isOn);
            _pendingWildCardId = null;
            _selectedCardId = null;
            _unoToggle.isOn = false;
        }

        private void SetMaxPlayers(int value)
        {
            _maxPlayers = Mathf.Clamp(value, 2, 10);
            _maxPlayersLabel.text = _maxPlayers + " 人";
        }

        private void SetAvatarIndex(int value)
        {
            _avatarIndex = (value % AvatarIds.Length + AvatarIds.Length) % AvatarIds.Length;
            if (_avatarPreview != null)
            {
                _avatarPreview.sprite = GetAvatarSprite(AvatarIds[_avatarIndex]);
                _avatarPreview.color = Color.white;
            }
            if (_avatarLabel != null)
            {
                _avatarLabel.text = AvatarLabels[_avatarIndex];
            }
        }

        private Sprite GetAvatarSprite(string avatarId)
        {
            var safeId = Array.IndexOf(AvatarIds, avatarId) >= 0 ? avatarId : "cat";
            if (_avatarSprites.TryGetValue(safeId, out var cached))
            {
                return cached;
            }

            var texture = Resources.Load<Texture2D>("Avatars/" + safeId);
            if (texture == null)
            {
                return null;
            }

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            var sprite = Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                texture.width,
                0,
                SpriteMeshType.FullRect);
            _avatarSprites[safeId] = sprite;
            return sprite;
        }

        private void ShowView(GameObject view)
        {
            _homeView.SetActive(view == _homeView);
            _roomView.SetActive(view == _roomView);
            _gameView.SetActive(view == _gameView);
        }

        private void RenderDiscardHistory()
        {
            for (var index = 0; index < _discardHistoryImages.Count; index++)
            {
                var visible = index < _discardHistoryCards.Count;
                _discardHistoryImages[index].gameObject.SetActive(visible);
                if (!visible)
                {
                    continue;
                }

                var card = _discardHistoryCards[index];
                _discardHistoryImages[index].color = CardColor(card.color) * new Color(0.78f, 0.78f, 0.78f, 0.76f);
                _discardHistoryLabels[index].text = CardLabel(card);
                _discardHistoryLabels[index].color = card.color == "yellow" ? UiFactory.Ink : Color.white;
            }
        }

        private void ShowTurnAnnouncement(string message, bool isMine)
        {
            if (_turnAnnouncementRoutine != null)
            {
                StopCoroutine(_turnAnnouncementRoutine);
            }
            _turnAnnouncementRoutine = StartCoroutine(TurnAnnouncementRoutine(message, isMine));
        }

        private IEnumerator TurnAnnouncementRoutine(string message, bool isMine)
        {
            _turnAnnouncement.text = message;
            _turnAnnouncement.color = isMine ? UiFactory.Ink : UiFactory.Accent;
            var panel = _turnAnnouncement.transform.parent.GetComponent<Image>();
            panel.color = isMine ? UiFactory.Accent : new Color(0.07f, 0.08f, 0.1f, 0.96f);
            var rect = panel.rectTransform;
            for (var elapsed = 0f; elapsed < 1.25f; elapsed += Time.unscaledDeltaTime)
            {
                var progress = Mathf.Clamp01(elapsed / 1.25f);
                _turnAnnouncementGroup.alpha = progress < 0.16f
                    ? progress / 0.16f
                    : progress > 0.72f ? 1f - (progress - 0.72f) / 0.28f : 1f;
                rect.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, Mathf.Min(1f, progress / 0.18f));
                yield return null;
            }
            _turnAnnouncementGroup.alpha = 0f;
            rect.localScale = Vector3.one;
            _turnAnnouncementRoutine = null;
        }

        private RectTransform CreateEffectCard(string name, CardSnapshot card, Vector2 size)
        {
            var image = UiFactory.Panel(name, _effectsLayer, CardColor(card.color));
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = size;
            var label = UiFactory.Label("Label", image.transform, CardLabel(card), card.kind == "number" ? 34 : 22, card.color == "yellow" ? UiFactory.Ink : Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(label.gameObject, Vector2.zero, Vector2.one, new Vector2(4, 4), new Vector2(-4, -4));
            var group = image.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            return rect;
        }

        private IEnumerator AnimatePlayedCard(GameSnapshot game)
        {
            if (game.topCard == null)
            {
                yield break;
            }

            var destination = _discardImage.rectTransform.position;
            var source = _effectsLayer.TransformPoint(new Vector3(0, -_effectsLayer.rect.height * 0.38f, 0));
            if (!string.IsNullOrWhiteSpace(game.lastPlayedByPlayerId) &&
                _playerPanelRects.TryGetValue(game.lastPlayedByPlayerId, out var playerPanel))
            {
                source = playerPanel.position;
            }

            var card = CreateEffectCard("PlayedCardEffect", game.topCard, new Vector2(100, 140));
            card.position = source;
            card.localScale = Vector3.one * 0.72f;
            const float duration = 0.46f;
            for (var elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                var progress = Mathf.Clamp01(elapsed / duration);
                var eased = 1f - Mathf.Pow(1f - progress, 3f);
                var position = Vector3.Lerp(source, destination, eased);
                position.y += Mathf.Sin(progress * Mathf.PI) * 82f;
                card.position = position;
                card.localScale = Vector3.one * Mathf.Lerp(0.72f, 1f, Mathf.Sin(progress * Mathf.PI * 0.5f));
                card.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(-12f, 4f, eased));
                yield return null;
            }
            Destroy(card.gameObject);
        }

        private IEnumerator AnimateShuffle(float delay)
        {
            if (delay > 0)
            {
                yield return new WaitForSecondsRealtime(delay);
            }

            var banner = UiFactory.Label("ShuffleBanner", _effectsLayer, "牌堆已重新洗牌", 23, UiFactory.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.Rect(banner.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170, 86), new Vector2(170, 134));
            var bannerGroup = banner.gameObject.AddComponent<CanvasGroup>();
            bannerGroup.blocksRaycasts = false;
            var cards = new List<(RectTransform Rect, CanvasGroup Group, float Delay)>();
            var source = _discardImage.rectTransform.position;
            var destination = _drawButton.GetComponent<RectTransform>().position;
            for (var index = 0; index < 7; index++)
            {
                var back = UiFactory.Panel("ShuffleCard" + index, _effectsLayer, UiFactory.Ink);
                var rect = back.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(70, 98);
                rect.position = source;
                var mark = UiFactory.Label("Mark", back.transform, "BG", 19, UiFactory.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
                UiFactory.Rect(mark.gameObject, Vector2.zero, Vector2.one, new Vector2(5, 5), new Vector2(-5, -5));
                var group = back.gameObject.AddComponent<CanvasGroup>();
                group.blocksRaycasts = false;
                group.alpha = 0f;
                cards.Add((rect, group, index * 0.04f));
            }

            const float duration = 0.62f;
            for (var elapsed = 0f; elapsed < duration + 0.28f; elapsed += Time.unscaledDeltaTime)
            {
                bannerGroup.alpha = Mathf.Sin(Mathf.Clamp01(elapsed / 0.9f) * Mathf.PI);
                foreach (var entry in cards)
                {
                    var progress = Mathf.Clamp01((elapsed - entry.Delay) / duration);
                    entry.Group.alpha = Mathf.Sin(progress * Mathf.PI);
                    var position = Vector3.Lerp(source, destination, progress);
                    position.y += Mathf.Sin(progress * Mathf.PI) * 75f;
                    entry.Rect.position = position;
                    entry.Rect.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(-18f, -3f, progress));
                }
                yield return null;
            }

            foreach (var entry in cards)
            {
                Destroy(entry.Rect.gameObject);
            }
            Destroy(banner.gameObject);
        }

        private void ShowToast(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            if (_toastRoutine != null)
            {
                StopCoroutine(_toastRoutine);
            }
            _toastRoutine = StartCoroutine(ToastRoutine(message));
        }

        private IEnumerator ToastRoutine(string message)
        {
            _toastLabel.text = message;
            _toastLabel.transform.parent.gameObject.SetActive(true);
            yield return new WaitForSecondsRealtime(3.2f);
            _toastLabel.transform.parent.gameObject.SetActive(false);
        }

        private void UpdateResponsiveLayout()
        {
            var canvasRect = _canvas.GetComponent<RectTransform>().rect;
            if (canvasRect.size == _lastCanvasSize)
            {
                return;
            }

            _lastCanvasSize = canvasRect.size;
            var homeWidth = Mathf.Min(560, canvasRect.width - 28);
            _homePanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, homeWidth);
            var roomWidth = Mathf.Min(780, canvasRect.width - 28);
            _roomPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, roomWidth);
        }

        private void UpdateTurnTimer()
        {
            var game = _client.Room?.game;
            if (game == null || game.status != "playing" || !DateTimeOffset.TryParse(game.turnDeadlineUtc, out var deadline))
            {
                _timerLabel.text = "--";
                return;
            }

            var seconds = Mathf.Max(0, (float)(deadline - DateTimeOffset.UtcNow).TotalSeconds);
            _timerLabel.text = Mathf.CeilToInt(seconds) + "s";
            _timerLabel.color = seconds <= 10 ? UiFactory.Danger : UiFactory.Accent;
        }

        private void RenderSettings(RoomSnapshot room)
        {
            var game = room?.game;
            if (game == null)
            {
                return;
            }

            var vote = game.endVote;
            if (vote != null)
            {
                var approved = new HashSet<string>(vote.approvedPlayerIds ?? Array.Empty<string>());
                var waitingNames = (game.players ?? Array.Empty<GamePlayer>())
                    .Where(player => !approved.Contains(player.playerId))
                    .Select(player => player.name)
                    .ToArray();
                _endVoteStatus.text = $"{vote.initiatorName} 请求提前结束本局。\n已同意 {approved.Count}/{game.players?.Length ?? 0}" +
                    (waitingNames.Length > 0 ? $" · 等待：{string.Join("、", waitingNames)}" : string.Empty);
                _requestEndButton.gameObject.SetActive(false);
                var canVote = game.status == "playing" && !approved.Contains(room.myPlayerId);
                _approveEndButton.gameObject.SetActive(canVote);
                _rejectEndButton.gameObject.SetActive(canVote);
                UpdateVoteCountdown(vote.deadlineUtc);
                return;
            }

            _endVoteCountdown.text = string.Empty;
            _endVoteStatus.text = "当前没有结束投票。";
            _approveEndButton.gameObject.SetActive(false);
            _rejectEndButton.gameObject.SetActive(false);
            _requestEndButton.gameObject.SetActive(game.status == "playing");
            UpdateRequestEndCooldown(game.endRequestCooldownUntilUtc);
        }

        private void UpdateSettingsTimer()
        {
            if (_settingsDialog == null || !_settingsDialog.activeSelf)
            {
                return;
            }

            RenderSettings(_client.Room);
        }

        private void UpdateVoteCountdown(string deadlineValue)
        {
            if (!DateTimeOffset.TryParse(deadlineValue, out var deadline))
            {
                _endVoteCountdown.text = string.Empty;
                return;
            }

            var seconds = Mathf.Max(0, Mathf.CeilToInt((float)(deadline - DateTimeOffset.UtcNow).TotalSeconds));
            _endVoteCountdown.text = seconds + "s";
        }

        private void UpdateRequestEndCooldown(string cooldownValue)
        {
            var seconds = DateTimeOffset.TryParse(cooldownValue, out var cooldownUntil)
                ? Mathf.Max(0, Mathf.CeilToInt((float)(cooldownUntil - DateTimeOffset.UtcNow).TotalSeconds))
                : 0;
            _requestEndButton.interactable = seconds == 0;
            _requestEndButton.GetComponentInChildren<Text>().text = seconds > 0
                ? seconds + " 秒后可再次请求"
                : "请求结束本局";
        }

        private void SetGameVolume(float value)
        {
            var volume = Mathf.Clamp01(value);
            AudioListener.volume = volume;
            PlayerPrefs.SetFloat("boardgame.volume", volume);
            PlayerPrefs.Save();
            if (_volumeValue != null)
            {
                _volumeValue.text = Mathf.RoundToInt(volume * 100) + "%";
            }
        }

        private void PlayEventSound(string eventName)
        {
            var clip = eventName switch
            {
                "card_played" or "card_drawn" or "end_vote_approved" => _tapClip,
                "end_vote_started" or "end_vote_rejected" => _alertClip,
                "match_finished" or "match_ended_by_vote" => _finishClip,
                _ => null
            };
            if (clip != null && AudioListener.volume > 0)
            {
                _audioSource.PlayOneShot(clip);
            }
        }

        private static AudioClip CreateToneClip(string name, float frequency, float duration)
        {
            const int sampleRate = 44100;
            var sampleCount = Mathf.Max(1, Mathf.CeilToInt(sampleRate * duration));
            var samples = new float[sampleCount];
            for (var index = 0; index < sampleCount; index++)
            {
                var progress = index / (float)sampleCount;
                samples[index] = Mathf.Sin(2 * Mathf.PI * frequency * index / sampleRate) * (1 - progress);
            }

            var clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void AddFieldLabel(Transform parent, string label, float y)
        {
            var text = UiFactory.Label(label, parent, label, 15, UiFactory.Muted, TextAnchor.MiddleLeft);
            Place(text.gameObject, 0, y, 480, 26);
        }

        private static void Place(GameObject gameObject, float x, float y, float width, float height)
        {
            var rect = gameObject.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void ClearChildren(Transform parent)
        {
            for (var index = parent.childCount - 1; index >= 0; index--)
            {
                Destroy(parent.GetChild(index).gameObject);
            }
        }

        private static void PlaceRingPanel(RectTransform panel, int relative, int count, float width, float height)
        {
            var parent = panel.parent as RectTransform;
            var parentWidth = parent != null && parent.rect.width > 1f ? parent.rect.width : 720f;
            var parentHeight = parent != null && parent.rect.height > 1f ? parent.rect.height : 292f;
            var angle = -Mathf.PI * 0.5f + Mathf.PI * 2f * relative / Mathf.Max(1, count);
            var radiusX = Mathf.Max(0, (parentWidth - width) * 0.5f);
            var radiusY = Mathf.Max(0, (parentHeight - height) * 0.5f);
            var x = parentWidth * 0.5f + Mathf.Cos(angle) * radiusX - width * 0.5f;
            var y = parentHeight * 0.5f + Mathf.Sin(angle) * radiusY - height * 0.5f;

            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.zero;
            panel.pivot = Vector2.zero;
            panel.anchoredPosition = new Vector2(x, y);
            panel.sizeDelta = new Vector2(width, height);
        }

        private static string SeatRelation(int relative, int count, string direction)
        {
            if (relative == 0)
            {
                return "我的座位";
            }

            if (count == 2)
            {
                return "上家 / 下家";
            }

            var nextOffset = direction == "clockwise" ? 1 : count - 1;
            if (relative == nextOffset)
            {
                return "下家";
            }

            return relative == count - nextOffset ? "上家" : "对家";
        }

        private static bool IsPlayable(CardSnapshot card, GameSnapshot game)
        {
            if (card == null || game?.topCard == null)
            {
                return false;
            }

            if ((game.myHand?.Length ?? 0) == 1 && card.kind != "number")
            {
                return false;
            }

            if (game.pendingDrawCount > 0)
            {
                if (game.topCard.kind == "drawTwo")
                {
                    return card.kind == "drawTwo" || card.kind == "wildDrawFour";
                }

                return game.topCard.kind == "wildDrawFour" && card.kind == "wildDrawFour";
            }

            if (!string.IsNullOrWhiteSpace(game.drawnCardId) && card.id != game.drawnCardId)
            {
                return false;
            }

            if (card.kind == "wild" || card.kind == "wildDrawFour")
            {
                return true;
            }

            if (card.color == game.activeColor || card.kind == game.topCard.kind)
            {
                return true;
            }

            return card.kind == "number" && game.topCard.kind == "number" && card.number == game.topCard.number;
        }

        private static string CardLabel(CardSnapshot card)
        {
            return card.kind switch
            {
                "number" => card.number.ToString(),
                "skip" => "跳过",
                "reverse" => "反转",
                "drawTwo" => "+2",
                "wild" => "万能",
                "wildDrawFour" => "+4",
                _ => "?"
            };
        }

        private static Color CardColor(string color)
        {
            return color switch
            {
                "red" => UiFactory.Danger,
                "yellow" => UiFactory.Yellow,
                "green" => UiFactory.Green,
                "blue" => UiFactory.Blue,
                _ => UiFactory.Ink
            };
        }

        private static string ColorName(string color)
        {
            return color switch
            {
                "red" => "红色",
                "yellow" => "黄色",
                "green" => "绿色",
                "blue" => "蓝色",
                _ => "万能"
            };
        }

        private static string FirstCharacter(string value) => string.IsNullOrWhiteSpace(value) ? "?" : value.Substring(0, 1);
    }
}
