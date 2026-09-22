using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using YeonsikPresence;
using YeonsikPresence.ControlTower.Models;
using TaskStatus = YeonsikPresence.ControlTower.Models.TaskStatus;
using Timer = System.Windows.Forms.Timer;

#pragma warning disable CS8618, CS8600, CS8625, CS8622

namespace YeonsikPresence.ControlTower.Views;

public sealed class ControlTowerView : UserControl
{
	private const string UnknownText = "정보 없음";

	private const string ExactExpiryUnavailableText = "정확한 만료 시각 미제공";

	private static readonly (string Key, string Label)[] TaskStatusFilters = new(string, string)[7]
	{
		("all", "전체"),
		("running", "진행 · 실행/최근 활동"),
		("input", "대기 · 입력 필요"),
		("approval", "대기 · 승인 필요"),
		("completed", "종료 · 완료"),
		("failed", "문제 · 실패"),
		("unknown", "기타 · 상태 불명")
	};

	private readonly Dictionary<string, Button> _taskStatusFilterButtons = new Dictionary<string, Button>(StringComparer.Ordinal);

	private ControlTowerSnapshot _currentSnapshot = ControlTowerSnapshot.Empty;

	private IReadOnlyList<TaskSnapshot> _allTasks = Array.Empty<TaskSnapshot>();

	private IReadOnlyList<DailyUsageBucket> _dailyUsageBuckets = Array.Empty<DailyUsageBucket>();

	private string _selectedTaskStatusFilterKey = TaskStatusFilters[0].Key;

	private DateTimeOffset? _nearestResetAt;

	private DateTimeOffset? _nearestCreditExpiryAt;

	private bool _creditExpiryHasExactTime = true;

	private IContainer? components;

	private TableLayoutPanel rootLayoutPanel;

	private GroupBox summaryGroupBox;

	private Panel summaryScrollPanel;

	private TableLayoutPanel summaryTableLayout;

	private Label connectionTitleLabel;

	private Label connectionValueLabel;

	private Label authTitleLabel;

	private Label authValueLabel;

	private Label planTitleLabel;

	private Label planValueLabel;

	private Label localTasksTitleLabel;

	private Label localTasksValueLabel;

	private Label runningTasksTitleLabel;

	private Label runningTasksValueLabel;

	private Label waitingTasksTitleLabel;

	private Label waitingTasksValueLabel;

	private Label failedTasksTitleLabel;

	private Label failedTasksValueLabel;

	private Label cloudTasksTitleLabel;

	private Label cloudTasksValueLabel;

	private Label currentUsageTitleLabel;

	private Label currentUsageValueLabel;

	private Label remainingRateTitleLabel;

	private Label remainingRateValueLabel;

	private Label nextResetTitleLabel;

	private Label nextResetValueLabel;

	private Label nextResetRemainingTitleLabel;

	private Label nextResetRemainingValueLabel;

	private Label resetCreditCountTitleLabel;

	private Label resetCreditCountValueLabel;

	private Label nearestCreditExpiryTitleLabel;

	private Label nearestCreditExpiryValueLabel;

	private TabControl mainTabControl;

	private TabPage tasksTabPage;

	private TabPage usageTabPage;

	private TabPage diagnosticsTabPage;

	private TableLayoutPanel tasksLayoutPanel;

	private FlowLayoutPanel tasksFilterPanel;

	private Label taskFilterTitleLabel;

	private DataGridView tasksDataGridView;

	private TableLayoutPanel usageLayoutPanel;

	private GroupBox usageSummaryGroupBox;

	private TableLayoutPanel usageSummaryTableLayout;

	private Label lifetimeTitleLabel;

	private Label lifetimeValueLabel;

	private Label todayTitleLabel;

	private Label todayValueLabel;

	private Label lastSevenDaysTitleLabel;

	private Label lastSevenDaysValueLabel;

	private Label peakTitleLabel;

	private Label peakValueLabel;

	private Label longestRunningTitleLabel;

	private Label longestRunningValueLabel;

	private Label currentStreakTitleLabel;

	private Label currentStreakValueLabel;

	private Label longestStreakTitleLabel;

	private Label longestStreakValueLabel;

	private SplitContainer usageDetailsSplitContainer;

	private SplitContainer dailyUsageSplitContainer;

	private GroupBox dailyBucketsGroupBox;

	private DataGridView dailyBucketsDataGridView;

	private GroupBox dailyUsageChartGroupBox;

	private Panel dailyUsageChartPanel;

	private TableLayoutPanel rateLimitLayoutPanel;

	private FlowLayoutPanel rateLimitSummaryPanel;

	private Label usageResetCreditsTitleLabel;

	private Label usageResetCreditsValueLabel;

	private Label usageNearestExpiryTitleLabel;

	private Label usageNearestExpiryValueLabel;

	private Label usageCreditNoteLabel;

	private GroupBox rateLimitsGroupBox;

	private DataGridView rateLimitsDataGridView;

	private Label rateLimitHintLabel;

	private TableLayoutPanel diagnosticsLayoutPanel;

	private GroupBox diagnosticsSummaryGroupBox;

	private TableLayoutPanel diagnosticsSummaryTableLayout;

	private Label lastSyncTitleLabel;

	private Label lastSyncValueLabel;

	private Label executableTitleLabel;

	private Label executableValueLabel;

	private Label connectionMethodTitleLabel;

	private Label connectionMethodValueLabel;

	private Label cloudCliTitleLabel;

	private Label cloudCliValueLabel;

	private Label loadedThreadsTitleLabel;

	private Label loadedThreadsValueLabel;

	private Label usageApiTitleLabel;

	private Label usageApiValueLabel;

	private GroupBox diagnosticsErrorsGroupBox;

	private TableLayoutPanel diagnosticsErrorsTableLayout;

	private Label authErrorTitleLabel;

	private TextBox authErrorTextBox;

	private Label jsonRpcErrorTitleLabel;

	private TextBox jsonRpcErrorTextBox;

	private Label stderrTitleLabel;

	private TextBox stderrTextBox;

	private TableLayoutPanel diagnosticsFooterLayout;

	private Label diagnosticsNoticeLabel;

	private FlowLayoutPanel diagnosticsButtonPanel;

	private Button refreshButton;

	private Button openLogFolderButton;

	private Timer countdownTimer;

	public event EventHandler? RefreshRequested;

	public event EventHandler? OpenLogFolderRequested;

	public ControlTowerView()
	{
		InitializeComponent();
		InitializeTaskFilter();
		InitializeTaskGrid();
		InitializeDailyUsageGrid();
		InitializeRateLimitGrid();
		UiStyles.ApplyControlTree(this);
		UiStyles.RegisterThemeRoot(this);
		UiTheme.ThemeChanged += UiTheme_ThemeChanged;
		UiStyles.ApplyButton(refreshButton!, UiButtonStyle.Secondary);
		UiStyles.ApplyButton(openLogFolderButton!, UiButtonStyle.Ghost);
		UpdateTaskStatusFilterButtonStyles();
	}

	public void Render(ControlTowerSnapshot snapshot)
	{
		ArgumentNullException.ThrowIfNull(snapshot, "snapshot");
		_currentSnapshot = snapshot;
		_allTasks = snapshot.Tasks ?? Array.Empty<TaskSnapshot>();
		_dailyUsageBuckets = snapshot.Usage?.DailyUsageBuckets?.ToArray() ?? Array.Empty<DailyUsageBucket>();
		_nearestResetAt = FindNearestResetAt(snapshot.RateLimits);
		(_nearestCreditExpiryAt, _creditExpiryHasExactTime) = GetNearestCreditExpiry(snapshot.RateLimits?.ResetCredits);
		RenderSummary(snapshot);
		ApplyTaskFilter();
		RenderUsage(snapshot);
		RenderDiagnostics(snapshot.Diagnostics);
		UpdateCountdownLabels();
		dailyUsageChartPanel.Invalidate();
	}

	private void InitializeTaskFilter()
	{
		int tabIndex = 1;
		(string, string)[] taskStatusFilters = TaskStatusFilters;
		for (int i = 0; i < taskStatusFilters.Length; i++)
		{
			(string, string) tuple = taskStatusFilters[i];
			string key = tuple.Item1;
			string label = tuple.Item2;
			Button button = new Button
			{
				AccessibleName = "상태 필터 " + label,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				FlatStyle = FlatStyle.Flat,
				Margin = new Padding(0, 0, 6, 0),
				MinimumSize = new Size(72, 32),
				Name = "taskStatusFilterButton_" + key,
				Padding = new Padding(8, 0, 8, 0),
				TabIndex = tabIndex++,
				Tag = key,
				Text = label,
				UseVisualStyleBackColor = false
			};
			button.Click += TaskStatusFilterButton_Click;
			tasksFilterPanel.Controls.Add(button);
			_taskStatusFilterButtons.Add(key, button);
		}
		UpdateTaskStatusFilterButtonStyles();
	}

	private void InitializeTaskGrid()
	{
		tasksDataGridView.AutoGenerateColumns = false;
		tasksDataGridView.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
		tasksDataGridView.Columns.Add(CreateTextColumn("source", "구분", 80));
		tasksDataGridView.Columns.Add(CreateTextColumn("name", "작업명", 220));
		tasksDataGridView.Columns.Add(CreateTextColumn("project", "프로젝트/cwd", 260));
		tasksDataGridView.Columns.Add(CreateTextColumn("status", "상태", 110));
		tasksDataGridView.Columns.Add(CreateTextColumn("confidence", "신뢰도", 90));
		tasksDataGridView.Columns.Add(CreateTextColumn("goal", "목표", 220));
		tasksDataGridView.Columns.Add(CreateTextColumn("progress", "계획 진행률", 110));
		tasksDataGridView.Columns.Add(CreateTextColumn("usedTokens", "사용 토큰", 110));
		tasksDataGridView.Columns.Add(CreateTextColumn("tokenBudget", "토큰 예산", 110));
		tasksDataGridView.Columns.Add(CreateTextColumn("elapsed", "실행시간", 100));
		tasksDataGridView.Columns.Add(CreateTextColumn("updatedAt", "마지막 갱신", 160));
		tasksDataGridView.Columns.Add(CreateTextColumn("needsInput", "입력/승인 필요", 120));
		tasksDataGridView.Columns.Add(CreateTextColumn("error", "오류", 240));
		tasksDataGridView.Columns.Add(CreateTextColumn("cloudMetadata", "Cloud 메타", 420));
	}

	private void InitializeDailyUsageGrid()
	{
		dailyBucketsDataGridView.AutoGenerateColumns = false;
		dailyBucketsDataGridView.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
		dailyBucketsDataGridView.Columns.Add(CreateFillColumn("date", "날짜", 45));
		dailyBucketsDataGridView.Columns.Add(CreateFillColumn("tokens", "토큰", 55));
	}

	private void InitializeRateLimitGrid()
	{
		rateLimitsDataGridView.AutoGenerateColumns = false;
		rateLimitsDataGridView.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
		rateLimitsDataGridView.Columns.Add(CreateFillColumn("bucket", "버킷", 140));
		rateLimitsDataGridView.Columns.Add(CreateTextColumn("window", "구간", 90));
		rateLimitsDataGridView.Columns.Add(CreateTextColumn("duration", "윈도우", 90));
		rateLimitsDataGridView.Columns.Add(CreateTextColumn("used", "사용률", 90));
		rateLimitsDataGridView.Columns.Add(CreateTextColumn("remaining", "잔여율", 90));
		rateLimitsDataGridView.Columns.Add(CreateTextColumn("resetAt", "초기화 시각", 170));
		rateLimitsDataGridView.Columns.Add(CreateTextColumn("countdown", "남은 시간", 110));
		rateLimitsDataGridView.Columns.Add(CreateFillColumn("details", "세부", 180));
	}

	private void RenderSummary(ControlTowerSnapshot snapshot)
	{
		connectionValueLabel.Text = FormatConnectionState(snapshot.Diagnostics.ConnectionState);
		authValueLabel.Text = FormatAuthentication(snapshot.Account);
		planValueLabel.Text = FirstKnown(snapshot.Account?.PlanType, GetDisplayedAccountRateLimits(snapshot.RateLimits).FirstOrDefault((RateLimitSnapshot limit) => !string.IsNullOrWhiteSpace(limit.PlanType))?.PlanType) ?? "정보 없음";
		TaskSnapshot[] localTasks = _allTasks.Where((TaskSnapshot task) => task.IsLocal).ToArray();
		TaskSnapshot[] cloudTasks = _allTasks.Where((TaskSnapshot task) => task.IsCloud).ToArray();
		TaskSnapshot[] runningTasks = _allTasks.Where(delegate(TaskSnapshot task)
		{
			TaskStatus status = task.Status;
			return (uint)status <= 1u;
		}).ToArray();
		TaskSnapshot[] inputTasks = _allTasks.Where((TaskSnapshot task) => task.InputRequired == true || task.Status == TaskStatus.InputRequired).ToArray();
		TaskSnapshot[] approvalTasks = _allTasks.Where((TaskSnapshot task) => task.ApprovalRequired == true || task.Status == TaskStatus.ApprovalRequired).ToArray();
		int waitingTotal = (from task in _allTasks.Where(delegate(TaskSnapshot task)
			{
				bool flag = task.InputRequired == true || task.ApprovalRequired == true;
				if (!flag)
				{
					TaskStatus status = task.Status;
					bool flag2 = (uint)(status - 2) <= 1u;
					flag = flag2;
				}
				return flag;
			})
			select task.Id ?? task.Name ?? Guid.NewGuid().ToString("N")).Distinct().Count();
		TaskSnapshot[] failedTasks = _allTasks.Where((TaskSnapshot task) => task.Status == TaskStatus.Failed).ToArray();
		localTasksValueLabel.Text = $"{localTasks.Length}개";
		cloudTasksValueLabel.Text = $"{cloudTasks.Length}개";
		runningTasksValueLabel.Text = $"{runningTasks.Length}개";
		waitingTasksValueLabel.Text = $"{waitingTotal}개 (입력 {inputTasks.Length} / 승인 {approvalTasks.Length})";
		failedTasksValueLabel.Text = $"{failedTasks.Length}개";
		(string, double?, double?)? usageWindow = GetCurrentUsageWindow(snapshot.RateLimits);
		currentUsageValueLabel.Text = ((!usageWindow.HasValue) ? "정보 없음" : (FormatPercent(usageWindow.Value.Item2) + " (" + usageWindow.Value.Item1 + ")"));
		remainingRateValueLabel.Text = ((!usageWindow.HasValue) ? "정보 없음" : (FormatPercent(usageWindow.Value.Item3) + " (" + usageWindow.Value.Item1 + ")"));
		nextResetValueLabel.Text = FormatDateTime(_nearestResetAt);
		Label label = resetCreditCountValueLabel;
		long? num = snapshot.RateLimits?.ResetCredits?.AvailableCount;
		object text;
		if (num.HasValue)
		{
			long availableCount = num.GetValueOrDefault();
			text = $"{availableCount}개";
		}
		else
		{
			text = "정보 없음";
		}
		label.Text = (string)text;
		nearestCreditExpiryValueLabel.Text = (((object)snapshot.RateLimits == null) ? "정보 없음" : (((object)snapshot.RateLimits.ResetCredits == null || !_creditExpiryHasExactTime) ? "정확한 만료 시각 미제공" : FormatCreditExpiryDateTime(_nearestCreditExpiryAt)));
	}

	private void RenderUsage(ControlTowerSnapshot snapshot)
	{
		UsageSnapshot usage = snapshot.Usage;
		DateOnly today = DateOnly.FromDateTime(DateTime.Now);
		lifetimeValueLabel.Text = FormatNumber(usage?.LifetimeTokens);
		todayValueLabel.Text = FormatNumber(usage?.GetTodayTokens(today));
		lastSevenDaysValueLabel.Text = FormatNumber(usage?.GetLastSevenDaysTokens(today));
		peakValueLabel.Text = FormatNumber(usage?.PeakDailyTokens);
		longestRunningValueLabel.Text = FormatDuration(usage?.LongestRunningTurnSec);
		currentStreakValueLabel.Text = FormatDays(usage?.CurrentStreakDays);
		longestStreakValueLabel.Text = FormatDays(usage?.LongestStreakDays);
		RenderDailyBuckets();
		RenderRateLimits(snapshot.RateLimits, snapshot.Diagnostics.ResetCreditDetailsStatus);
	}

	private void RenderDailyBuckets()
	{
		dailyBucketsDataGridView.Rows.Clear();
		foreach (DailyUsageBucket bucket in _dailyUsageBuckets.OrderByDescending((DailyUsageBucket dailyUsageBucket) => dailyUsageBucket.StartDate))
		{
			dailyBucketsDataGridView.Rows.Add(bucket.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? bucket.RawStartDate ?? "정보 없음", FormatNumber(bucket.Tokens));
		}
	}

	private void RenderRateLimits(RateLimitCollection? rateLimits, string? resetCreditDetailsStatus)
	{
		rateLimitsDataGridView.Rows.Clear();
		foreach (RateLimitSnapshot limit in GetDisplayedAccountRateLimits(rateLimits))
		{
			AddRateLimitWindowRow(limit, "Primary", limit.Primary);
			AddRateLimitWindowRow(limit, "Secondary", limit.Secondary);
			IndividualRateLimitSnapshot individualLimit = limit.IndividualLimit;
			if ((object)individualLimit != null)
			{
				rateLimitsDataGridView.Rows.Add(FormatRateLimitName(limit), "개별 한도", "정보 없음", individualLimit.Used ?? "정보 없음", FormatPercent(individualLimit.RemainingPercent), FormatDateTime(individualLimit.ResetsAtLocal), FormatCountdown(individualLimit.ResetsAtLocal, "정보 없음", "이미 지남"), individualLimit.Limit ?? "정보 없음");
			}
		}
		if (rateLimitsDataGridView.Rows.Count == 0)
		{
			rateLimitsDataGridView.Rows.Add("정보 없음", "정보 없음", "정보 없음", "정보 없음", "정보 없음", "정보 없음", "정보 없음", "정보 없음");
		}
		Label label = usageResetCreditsValueLabel;
		long? num = rateLimits?.ResetCredits?.AvailableCount;
		object text;
		if (num.HasValue)
		{
			long availableCount = num.GetValueOrDefault();
			text = $"{availableCount}개";
		}
		else
		{
			text = "정보 없음";
		}
		label.Text = (string)text;
		if ((object)rateLimits == null)
		{
			usageNearestExpiryValueLabel.Text = "정보 없음";
			usageCreditNoteLabel.Text = FormatResetCreditDetailsNote(resetCreditDetailsStatus);
		}
		else if ((object)rateLimits.ResetCredits == null)
		{
			usageNearestExpiryValueLabel.Text = "정확한 만료 시각 미제공";
			usageCreditNoteLabel.Text = FormatResetCreditDetailsNote(resetCreditDetailsStatus, "서버에서 초기화권 상세를 제공하지 않았습니다.");
		}
		else if (_creditExpiryHasExactTime)
		{
			usageNearestExpiryValueLabel.Text = FormatCreditExpiryDateTime(_nearestCreditExpiryAt);
			usageCreditNoteLabel.Text = FormatResetCreditDetailsNote(resetCreditDetailsStatus);
		}
		else
		{
			usageNearestExpiryValueLabel.Text = "정확한 만료 시각 미제공";
			usageCreditNoteLabel.Text = FormatResetCreditDetailsNote(resetCreditDetailsStatus, "서버에서 정확한 만료 시각을 제공하지 않았습니다.");
		}
	}

	private void RenderDiagnostics(ControlTowerDiagnostics diagnostics)
	{
		lastSyncValueLabel.Text = FormatDateTime(diagnostics.LastSuccessfulSync);
		executableValueLabel.Text = (string.IsNullOrWhiteSpace(diagnostics.ExecutableResult) ? "정보 없음" : diagnostics.ExecutableResult);
		connectionMethodValueLabel.Text = (string.IsNullOrWhiteSpace(diagnostics.ConnectionMethod) ? "정보 없음" : diagnostics.ConnectionMethod);
		cloudCliValueLabel.Text = FormatCloudCli(diagnostics);
		loadedThreadsValueLabel.Text = diagnostics.LoadedThreadCount?.ToString(CultureInfo.InvariantCulture) ?? "정보 없음";
		string usageApi = FormatAvailability(diagnostics.UsageApiAvailable);
		usageApiValueLabel.Text = (string.IsNullOrWhiteSpace(diagnostics.ResetCreditDetailsStatus) ? usageApi : (usageApi + " / 초기화권: " + diagnostics.ResetCreditDetailsStatus));
		authErrorTextBox.Text = EmptyToUnknown(diagnostics.AuthenticationError);
		jsonRpcErrorTextBox.Text = EmptyToUnknown(diagnostics.JsonRpcError);
		stderrTextBox.Text = EmptyToUnknown(diagnostics.LastStderrSummary);
	}

	private void ApplyTaskFilter()
	{
		IEnumerable<TaskSnapshot> source = _allTasks.Where((TaskSnapshot task2) => MatchesFilter(task2, _selectedTaskStatusFilterKey));
		tasksDataGridView.Rows.Clear();
		foreach (TaskSnapshot task in source.OrderByDescending((TaskSnapshot taskSnapshot) => taskSnapshot.UpdatedAt ?? taskSnapshot.CreatedAt ?? DateTimeOffset.MinValue))
		{
			GoalSnapshot goal = task.Goal;
			double? progress = task.PlanProgressPercent;
			long? usedTokens = task.UsedTokens ?? goal?.TokensUsed;
			long? tokenBudget = task.TokenBudget ?? goal?.TokenBudget;
			long? elapsedSeconds = task.ElapsedSeconds ?? goal?.TimeUsedSeconds;
			int rowIndex = tasksDataGridView.Rows.Add(task.IsLocal ? "Local" : "Cloud", task.Name ?? task.Id ?? "정보 없음", FormatProjectAndCwd(task), FormatTaskStatus(task.Status, task.RawStatus), FormatConfidence(task.Confidence), FormatGoal(task.Goal), FormatPercent(progress), FormatNumber(usedTokens), FormatNumber(tokenBudget), FormatDuration(elapsedSeconds), FormatDateTime(task.UpdatedAt ?? task.CreatedAt), FormatTaskNeeds(task), task.ErrorSummary ?? "정보 없음", FormatCloudMetadata(task));
			ApplyTaskStatusStyle(tasksDataGridView.Rows[rowIndex], task.Status);
		}
	}

	private void AddRateLimitWindowRow(RateLimitSnapshot limit, string windowLabel, RateLimitWindow? window)
	{
		if ((object)window != null)
		{
			DataGridViewRowCollection rows = rateLimitsDataGridView.Rows;
			object[] obj = new object[8]
			{
				FormatRateLimitName(limit),
				windowLabel,
				null,
				null,
				null,
				null,
				null,
				null
			};
			long? windowDurationMinutes = window.WindowDurationMinutes;
			object obj2;
			if (windowDurationMinutes.HasValue)
			{
				long minutes = windowDurationMinutes.GetValueOrDefault();
				obj2 = $"{minutes}분";
			}
			else
			{
				obj2 = "정보 없음";
			}
			obj[2] = obj2;
			obj[3] = FormatPercent(window.UsedPercent);
			obj[4] = FormatPercent(window.RemainingPercent);
			obj[5] = FormatDateTime(window.ResetsAtLocal);
			obj[6] = FormatCountdown(window.ResetsAtLocal, "정보 없음", "이미 지남");
			obj[7] = BuildRateLimitDetails(limit);
			rows.Add(obj);
		}
	}

	private void UpdateCountdownLabels()
	{
		nextResetRemainingValueLabel.Text = FormatCountdown(_nearestResetAt, "정보 없음", "이미 지남");
		if ((object)_currentSnapshot.RateLimits == null)
		{
			nearestCreditExpiryValueLabel.Text = "정보 없음";
			usageNearestExpiryValueLabel.Text = "정보 없음";
		}
		else if ((object)_currentSnapshot.RateLimits.ResetCredits == null || !_creditExpiryHasExactTime)
		{
			nearestCreditExpiryValueLabel.Text = "정확한 만료 시각 미제공";
			usageNearestExpiryValueLabel.Text = "정확한 만료 시각 미제공";
		}
		else
		{
			string creditExpiryText = FormatCreditExpiryDateTimeWithCountdown(_nearestCreditExpiryAt);
			nearestCreditExpiryValueLabel.Text = creditExpiryText;
			usageNearestExpiryValueLabel.Text = creditExpiryText;
		}
	}

	private void TaskStatusFilterButton_Click(object? sender, EventArgs e)
	{
		if (sender is Button { Tag: string key } && _taskStatusFilterButtons.ContainsKey(key))
		{
			_selectedTaskStatusFilterKey = key;
			UpdateTaskStatusFilterButtonStyles();
			ApplyTaskFilter();
		}
	}

	private void UpdateTaskStatusFilterButtonStyles()
	{
		foreach (KeyValuePair<string, Button> taskStatusFilterButton in _taskStatusFilterButtons)
		{
			taskStatusFilterButton.Deconstruct(out var key, out var value);
			string text = key;
			Button button = value;
			bool isSelected = string.Equals(text, _selectedTaskStatusFilterKey, StringComparison.Ordinal);
			UiStyles.ApplyButton(
				button,
				isSelected ? UiButtonStyle.Primary : UiButtonStyle.Ghost,
				isSelected ? GetTaskStatusAccent(text) : UiSemanticAccent.None);
		}
	}

	private static UiSemanticAccent GetTaskStatusAccent(string key)
	{
		return key switch
		{
			"running" => UiSemanticAccent.Info,
			"input" => UiSemanticAccent.Warning,
			"approval" => UiSemanticAccent.Warning,
			"completed" => UiSemanticAccent.Completed,
			"failed" => UiSemanticAccent.Danger,
			"unknown" => UiSemanticAccent.Muted,
			_ => UiSemanticAccent.Primary,
		};
	}

	private void UiTheme_ThemeChanged(object? sender, EventArgs e)
	{
		if (IsDisposed || Disposing)
		{
			return;
		}

		if (InvokeRequired)
		{
			if (IsHandleCreated)
			{
				BeginInvoke(() => UiTheme_ThemeChanged(sender, e));
			}

			return;
		}

		UiStyles.ApplyControlTree(this);
		UpdateTaskStatusFilterButtonStyles();
		Render(_currentSnapshot);
	}

	private void RefreshButton_Click(object? sender, EventArgs e)
	{
		this.RefreshRequested?.Invoke(this, EventArgs.Empty);
	}

	private void OpenLogFolderButton_Click(object? sender, EventArgs e)
	{
		this.OpenLogFolderRequested?.Invoke(this, EventArgs.Empty);
	}

	private void CountdownTimer_Tick(object? sender, EventArgs e)
	{
		UpdateCountdownLabels();
	}

	private void DailyUsageChartPanel_Paint(object? sender, PaintEventArgs e)
	{
		e.Graphics.Clear(UiTheme.Surface);
		if (_dailyUsageBuckets.Count == 0)
		{
			TextRenderer.DrawText(e.Graphics, "표시할 일별 사용량이 없습니다.", Font, dailyUsageChartPanel.ClientRectangle, UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
			return;
		}
		DailyUsageBucket[] validBuckets = (from dailyUsageBucket in _dailyUsageBuckets.Where(delegate(DailyUsageBucket dailyUsageBucket)
			{
				long? tokens2 = dailyUsageBucket.Tokens;
				return tokens2.HasValue && tokens2.GetValueOrDefault() >= 0;
			})
			orderby dailyUsageBucket.StartDate ?? DateOnly.MinValue
			select dailyUsageBucket).ToArray();
		if (validBuckets.Length == 0)
		{
			TextRenderer.DrawText(e.Graphics, "버킷 토큰 값이 없어 차트를 그릴 수 없습니다.", Font, dailyUsageChartPanel.ClientRectangle, UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
			return;
		}
		Rectangle bounds = dailyUsageChartPanel.ClientRectangle;
		int paddingLeft = 16;
		int paddingRight = 12;
		int paddingTop = 12;
		int paddingBottom = 24;
		int plotWidth = Math.Max(1, bounds.Width - paddingLeft - paddingRight);
		int plotHeight = Math.Max(1, bounds.Height - paddingTop - paddingBottom);
		long maxTokens = validBuckets.Max((DailyUsageBucket dailyUsageBucket) => dailyUsageBucket.Tokens.GetValueOrDefault());
		using Pen axisPen = new Pen(UiTheme.Border, 1f);
		using SolidBrush barBrush = new SolidBrush(UiTheme.Info);
		using SolidBrush labelBrush = new SolidBrush(UiTheme.TextSecondary);
		e.Graphics.DrawLine(axisPen, paddingLeft, paddingTop + plotHeight, paddingLeft + plotWidth, paddingTop + plotHeight);
		int barSpacing = 6;
		int barWidth = Math.Max(12, (plotWidth - (validBuckets.Length - 1) * barSpacing) / Math.Max(validBuckets.Length, 1));
		for (int i = 0; i < validBuckets.Length; i++)
		{
			DailyUsageBucket bucket = validBuckets[i];
			long tokens = bucket.Tokens.GetValueOrDefault();
			int barHeight = ((maxTokens > 0) ? ((int)Math.Round((double)tokens * 1.0 / (double)maxTokens * (double)plotHeight)) : 0);
			int x = paddingLeft + i * (barWidth + barSpacing);
			int y = paddingTop + plotHeight - barHeight;
			e.Graphics.FillRectangle(barBrush, x, y, barWidth, barHeight);
			string label = bucket.StartDate?.ToString("MM-dd", CultureInfo.InvariantCulture) ?? bucket.RawStartDate ?? "?";
			TextRenderer.DrawText(bounds: new Rectangle(x - 8, paddingTop + plotHeight + 4, barWidth + 16, 16), dc: e.Graphics, text: label, font: Font, foreColor: labelBrush.Color, flags: TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
		}
	}

	private static DataGridViewTextBoxColumn CreateTextColumn(string name, string headerText, int width)
	{
		return new DataGridViewTextBoxColumn
		{
			Name = name,
			HeaderText = headerText,
			Width = width,
			ReadOnly = true,
			SortMode = DataGridViewColumnSortMode.Automatic
		};
	}

	private static DataGridViewTextBoxColumn CreateFillColumn(string name, string headerText, int fillWeight)
	{
		return new DataGridViewTextBoxColumn
		{
			Name = name,
			HeaderText = headerText,
			AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
			FillWeight = fillWeight,
			ReadOnly = true,
			SortMode = DataGridViewColumnSortMode.Automatic
		};
	}

	private static bool MatchesFilter(TaskSnapshot task, string filter)
	{
		switch (filter)
		{
		case "all":
			return true;
		case "running":
		{
			TaskStatus status = task.Status;
			return (uint)status <= 1u;
		}
		case "input":
			return task.Status == TaskStatus.InputRequired || task.InputRequired == true;
		case "approval":
			return task.Status == TaskStatus.ApprovalRequired || task.ApprovalRequired == true;
		case "completed":
			return task.Status == TaskStatus.Completed;
		case "failed":
			return task.Status == TaskStatus.Failed;
		case "unknown":
			return task.Status == TaskStatus.Unknown;
		default:
			return true;
		}
	}

	private static void ApplyTaskStatusStyle(DataGridViewRow row, TaskStatus status)
	{
		var (background, foreground) = status switch
		{
			TaskStatus.Running => (UiTheme.InfoSurface, UiTheme.Info),
			TaskStatus.RecentlyActive => (UiTheme.InfoSurface, UiTheme.RecentlyActive),
			TaskStatus.InputRequired => (UiTheme.WarningSurface, UiTheme.Warning),
			TaskStatus.ApprovalRequired => (UiTheme.WarningSurface, UiTheme.Warning),
			TaskStatus.Completed => (UiTheme.SuccessSurface, UiTheme.Success),
			TaskStatus.Failed => (UiTheme.DangerSurface, UiTheme.Danger),
			TaskStatus.Idle => (UiTheme.SurfaceSubtle, UiTheme.TextMuted),
			_ => (UiTheme.WorkspaceBackground, UiTheme.TextMuted),
		};
		DataGridViewCell dataGridViewCell = row.Cells["status"];
		dataGridViewCell.Style.BackColor = background;
		dataGridViewCell.Style.ForeColor = foreground;
		dataGridViewCell.Style.SelectionBackColor = foreground;
		dataGridViewCell.Style.SelectionForeColor = UiTheme.TextPrimary;
	}

	private static string FormatConnectionState(CodexConnectionState state)
	{
		return state switch
		{
			CodexConnectionState.Connected => "연결됨",
			CodexConnectionState.Connecting => "연결 중",
			CodexConnectionState.Disconnected => "연결 끊김",
			CodexConnectionState.CliMissing => "Codex CLI 없음",
			CodexConnectionState.AuthenticationRequired => "인증 필요",
			CodexConnectionState.StartFailed => "시작 실패",
			CodexConnectionState.ProtocolError => "프로토콜 오류",
			CodexConnectionState.Offline => "오프라인",
			_ => "정보 없음",
		};
	}

	private static string FormatAuthentication(AccountSnapshot? account)
	{
		if ((object)account == null)
		{
			return "정보 없음";
		}
		if (account.Authenticated == true)
		{
			string mode = FirstKnown(account.AuthMode, account.AccountType);
			if (mode != null)
			{
				return "인증됨 (" + mode + ")";
			}
			return "인증됨";
		}
		if (account.RequiresOpenAIAuth == true)
		{
			return "OpenAI 인증 필요";
		}
		if (account.Authenticated == false)
		{
			return "인증 안 됨";
		}
		return "정보 없음";
	}

	private static string FormatCloudCli(ControlTowerDiagnostics diagnostics)
	{
		string availability = FormatAvailability(diagnostics.CloudCliAvailable);
		string status = (string.IsNullOrWhiteSpace(diagnostics.CloudCliStatus) ? null : diagnostics.CloudCliStatus);
		if (status != null)
		{
			return availability + " / " + status;
		}
		return availability;
	}

	private static string FormatAvailability(bool? available)
	{
		if (available.HasValue)
		{
			if (available == true)
			{
				return "사용 가능";
			}
			return "사용 불가";
		}
		return "정보 없음";
	}

	private static string FormatResetCreditDetailsNote(string? status, string? fallback = null)
	{
		if (!string.IsNullOrWhiteSpace(status))
		{
			return "초기화권 상세: " + status;
		}
		return fallback ?? string.Empty;
	}

	private static string FormatTaskStatus(TaskStatus status, string? rawStatus)
	{
		string translated = status switch
		{
			TaskStatus.Running => "실행 중",
			TaskStatus.RecentlyActive => "최근 활동",
			TaskStatus.InputRequired => "입력 필요",
			TaskStatus.ApprovalRequired => "승인 필요",
			TaskStatus.Idle => "대기",
			TaskStatus.Failed => "실패",
			TaskStatus.Completed => "완료",
			TaskStatus.Unknown => "상태 불명",
			_ => "상태 불명",
		};
		if (status != TaskStatus.RecentlyActive && !string.IsNullOrWhiteSpace(rawStatus))
		{
			return translated + " (" + rawStatus + ")";
		}
		return translated;
	}

	private static string FormatConfidence(DataConfidence confidence)
	{
		return confidence switch
		{
			DataConfidence.Live => "Live",
			DataConfidence.Observed => "Observed",
			DataConfidence.Persisted => "Persisted",
			DataConfidence.Cloud => "Cloud",
			_ => "Unknown",
		};
	}

	private static string FormatTaskNeeds(TaskSnapshot task)
	{
		List<string> parts = new List<string>(2);
		if (task.InputRequired == true || task.Status == TaskStatus.InputRequired)
		{
			parts.Add("입력");
		}
		if (task.ApprovalRequired == true || task.Status == TaskStatus.ApprovalRequired)
		{
			parts.Add("승인");
		}
		if (parts.Count > 0)
		{
			return string.Join(" / ", parts);
		}
		if (task.InputRequired != false || task.ApprovalRequired != false)
		{
			return "정보 없음";
		}
		return "없음";
	}

	private static string FormatProjectAndCwd(TaskSnapshot task)
	{
		string project = task.Project;
		string cwd = task.Cwd;
		if (!string.IsNullOrWhiteSpace(project) && !string.IsNullOrWhiteSpace(cwd))
		{
			return project + " | " + cwd;
		}
		return FirstKnown(project, cwd) ?? "정보 없음";
	}

	private static string FormatGoal(GoalSnapshot? goal)
	{
		if ((object)goal == null)
		{
			return "정보 없음";
		}
		string status = goal.Status switch
		{
			GoalStatus.Active => "진행 중",
			GoalStatus.Paused => "일시 중지",
			GoalStatus.Complete => "완료",
			GoalStatus.BudgetLimited => "예산 제한",
			GoalStatus.Blocked => "차단",
			GoalStatus.UsageLimited => "사용량 제한",
			_ => string.IsNullOrWhiteSpace(goal.RawStatus) ? "상태 불명" : goal.RawStatus,
		};
		if (!string.IsNullOrWhiteSpace(goal.Objective))
		{
			return goal.Objective + " [" + status + "]";
		}
		return status;
	}

	private static string FormatCloudMetadata(TaskSnapshot task)
	{
		if (!task.IsCloud)
		{
			return "해당 없음";
		}
		List<string> details = new List<string>(7);
		AddCloudMetadata(details, "ID", task.Id);
		AddCloudMetadata(details, "URL", task.Url);
		AddCloudMetadata(details, "환경 ID", task.EnvironmentId);
		AddCloudMetadata(details, "환경", task.EnvironmentLabel);
		AddCloudMetadata(details, "요약", task.Summary);
		bool? isReview = task.IsReview;
		if (isReview.HasValue)
		{
			bool isReview2 = isReview == true;
			details.Add("검토: " + (isReview2 ? "예" : "아니오"));
		}
		long? attemptTotal = task.AttemptTotal;
		if (attemptTotal.HasValue)
		{
			details.Add("시도: " + attemptTotal.GetValueOrDefault().ToString(CultureInfo.InvariantCulture));
		}
		if (details.Count != 0)
		{
			return string.Join(" | ", details);
		}
		return "정보 없음";
	}

	private static void AddCloudMetadata(ICollection<string> details, string label, string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			details.Add(label + ": " + value);
		}
	}

	private static string FormatRateLimitName(RateLimitSnapshot limit)
	{
		return FirstKnown(limit.LimitName, limit.LimitId) ?? "정보 없음";
	}

	private static IReadOnlyList<RateLimitSnapshot> GetDisplayedAccountRateLimits(RateLimitCollection? rateLimits)
	{
		if ((object)rateLimits == null)
		{
			return Array.Empty<RateLimitSnapshot>();
		}
		RateLimitSnapshot canonicalAccountLimit = rateLimits.EffectiveLimits.FirstOrDefault((RateLimitSnapshot limit) => string.Equals(limit.LimitId, "codex", StringComparison.OrdinalIgnoreCase));
		if ((object)canonicalAccountLimit != null)
		{
			return new RateLimitSnapshot[1] { canonicalAccountLimit };
		}
		RateLimitSnapshot fallback = rateLimits.Fallback;
		if ((object)fallback != null && (string.IsNullOrWhiteSpace(fallback.LimitId) || string.Equals(fallback.LimitId, "codex", StringComparison.OrdinalIgnoreCase)))
		{
			return new RateLimitSnapshot[1] { fallback };
		}
		return Array.Empty<RateLimitSnapshot>();
	}

	private static string BuildRateLimitDetails(RateLimitSnapshot limit)
	{
		List<string> details = new List<string>(3);
		if (!string.IsNullOrWhiteSpace(limit.PlanType))
		{
			details.Add(limit.PlanType);
		}
		if (limit.SpendControlReached == true)
		{
			details.Add("Spend control 도달");
		}
		if (!string.IsNullOrWhiteSpace(limit.RateLimitReachedType))
		{
			details.Add(limit.RateLimitReachedType);
		}
		if (details.Count != 0)
		{
			return string.Join(" / ", details);
		}
		return "정보 없음";
	}

	private static string FormatNumber(long? value)
	{
		return value?.ToString("N0", CultureInfo.InvariantCulture) ?? "정보 없음";
	}

	private static string FormatDays(long? days)
	{
		if (days.HasValue)
		{
			long value = days.GetValueOrDefault();
			return $"{value}일";
		}
		return "정보 없음";
	}

	private static string FormatPercent(double? value)
	{
		if (value.HasValue)
		{
			double percent = value.GetValueOrDefault();
			return $"{percent:0.##}%";
		}
		return "정보 없음";
	}

	private static string FormatDuration(long? totalSeconds)
	{
		if (totalSeconds.HasValue)
		{
			long seconds = totalSeconds.GetValueOrDefault();
			return FormatTimeSpan(TimeSpan.FromSeconds(Math.Max(0L, seconds)));
		}
		return "정보 없음";
	}

	private static string FormatDateTime(DateTimeOffset? value)
	{
		return value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "정보 없음";
	}

	private static string FormatCreditExpiryDateTime(DateTimeOffset? value)
	{
		return value?.ToLocalTime().ToString("MM/dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "정보 없음";
	}

	private static string FormatCreditExpiryDateTimeWithCountdown(DateTimeOffset? value)
	{
		if (value.HasValue)
		{
			DateTimeOffset dateTime = value.GetValueOrDefault();
			string countdown = FormatCountdown(dateTime, "정보 없음", "이미 만료됨");
			return FormatCreditExpiryDateTime(dateTime) + " (" + countdown + ")";
		}
		return "정보 없음";
	}

	private static string FormatDateTimeWithCountdown(DateTimeOffset? value)
	{
		if (value.HasValue)
		{
			DateTimeOffset dateTime = value.GetValueOrDefault();
			string countdown = FormatCountdown(dateTime, "정보 없음", "이미 만료됨");
			return FormatDateTime(dateTime) + " (" + countdown + ")";
		}
		return "정보 없음";
	}

	private static string FormatCountdown(DateTimeOffset? target, string nullText, string passedText)
	{
		if (!target.HasValue)
		{
			return nullText;
		}
		TimeSpan remaining = target.GetValueOrDefault().ToLocalTime() - DateTimeOffset.Now;
		if (remaining <= TimeSpan.Zero)
		{
			return passedText;
		}
		return FormatTimeSpan(remaining);
	}

	private static string FormatTimeSpan(TimeSpan timeSpan)
	{
		if (timeSpan.TotalDays >= 1.0)
		{
			return $"{(int)timeSpan.TotalDays}일 {timeSpan:hh\\:mm\\:ss}";
		}
		return timeSpan.ToString("hh\\:mm\\:ss", CultureInfo.InvariantCulture);
	}

	private static string EmptyToUnknown(string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			return value;
		}
		return "정보 없음";
	}

	private static string? FirstKnown(params string?[] values)
	{
		return values.FirstOrDefault((string value) => !string.IsNullOrWhiteSpace(value));
	}

	private static DateTimeOffset? FindNearestResetAt(RateLimitCollection? rateLimits)
	{
		if ((object)rateLimits == null)
		{
			return null;
		}
		List<DateTimeOffset> candidates = new List<DateTimeOffset>();
		foreach (RateLimitSnapshot limit in GetDisplayedAccountRateLimits(rateLimits))
		{
			TryAddFutureOrKnown(candidates, limit.Primary?.ResetsAtLocal);
			TryAddFutureOrKnown(candidates, limit.Secondary?.ResetsAtLocal);
			TryAddFutureOrKnown(candidates, limit.IndividualLimit?.ResetsAtLocal);
		}
		return PickNearest(candidates);
	}

	private static (DateTimeOffset? ExpiresAt, bool HasExactTime) GetNearestCreditExpiry(ResetCreditCollection? resetCredits)
	{
		if (resetCredits?.Credits == null || resetCredits.Credits.Count == 0)
		{
			return (ExpiresAt: null, HasExactTime: (object)resetCredits == null);
		}
		List<DateTimeOffset> candidates = new List<DateTimeOffset>();
		bool missingExactTime = false;
		foreach (ResetCreditSnapshot credit in resetCredits.Credits)
		{
			DateTimeOffset? expiresAtLocal = credit.ExpiresAtLocal;
			if (expiresAtLocal.HasValue)
			{
				DateTimeOffset expiresAt = expiresAtLocal.GetValueOrDefault();
				candidates.Add(expiresAt);
			}
			else
			{
				missingExactTime = true;
			}
		}
		if (candidates.Count == 0)
		{
			return (ExpiresAt: null, HasExactTime: false);
		}
		return (ExpiresAt: PickNearest(candidates), HasExactTime: !missingExactTime);
	}

	private static (string Label, double? UsedPercent, double? RemainingPercent)? GetCurrentUsageWindow(RateLimitCollection? rateLimits)
	{
		if ((object)rateLimits == null)
		{
			return null;
		}
		foreach (RateLimitSnapshot limit in GetDisplayedAccountRateLimits(rateLimits))
		{
			RateLimitWindow primary = limit.Primary;
			if ((object)primary != null)
			{
				return (FormatRateLimitName(limit) + " / Primary", primary.UsedPercent, primary.RemainingPercent);
			}
			RateLimitWindow secondary = limit.Secondary;
			if ((object)secondary != null)
			{
				return (FormatRateLimitName(limit) + " / Secondary", secondary.UsedPercent, secondary.RemainingPercent);
			}
			IndividualRateLimitSnapshot individualLimit = limit.IndividualLimit;
			if ((object)individualLimit != null)
			{
				return (FormatRateLimitName(limit) + " / 개별", null, individualLimit.RemainingPercent);
			}
		}
		return null;
	}

	private static void TryAddFutureOrKnown(ICollection<DateTimeOffset> candidates, DateTimeOffset? value)
	{
		if (value.HasValue)
		{
			DateTimeOffset dateTime = value.GetValueOrDefault();
			candidates.Add(dateTime);
		}
	}

	private static DateTimeOffset? PickNearest(IEnumerable<DateTimeOffset> values)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		DateTimeOffset[] future = (from value in values
			where value >= now
			orderby value
			select value).ToArray();
		if (future.Length != 0)
		{
			return future[0];
		}
		DateTimeOffset[] any = values.OrderBy((DateTimeOffset value) => value).ToArray();
		if (any.Length == 0)
		{
			return null;
		}
		return any[0];
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing && components != null)
		{
			UiTheme.ThemeChanged -= UiTheme_ThemeChanged;
			components.Dispose();
		}
		base.Dispose(disposing);
	}

	private void InitializeComponent()
	{
		this.components = new System.ComponentModel.Container();
		this.rootLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
		this.summaryGroupBox = new UiCardGroupBox();
		this.summaryScrollPanel = new System.Windows.Forms.Panel();
		this.summaryTableLayout = new System.Windows.Forms.TableLayoutPanel();
		this.connectionTitleLabel = new System.Windows.Forms.Label();
		this.connectionValueLabel = new System.Windows.Forms.Label();
		this.authTitleLabel = new System.Windows.Forms.Label();
		this.authValueLabel = new System.Windows.Forms.Label();
		this.planTitleLabel = new System.Windows.Forms.Label();
		this.planValueLabel = new System.Windows.Forms.Label();
		this.localTasksTitleLabel = new System.Windows.Forms.Label();
		this.localTasksValueLabel = new System.Windows.Forms.Label();
		this.runningTasksTitleLabel = new System.Windows.Forms.Label();
		this.runningTasksValueLabel = new System.Windows.Forms.Label();
		this.waitingTasksTitleLabel = new System.Windows.Forms.Label();
		this.waitingTasksValueLabel = new System.Windows.Forms.Label();
		this.failedTasksTitleLabel = new System.Windows.Forms.Label();
		this.failedTasksValueLabel = new System.Windows.Forms.Label();
		this.cloudTasksTitleLabel = new System.Windows.Forms.Label();
		this.cloudTasksValueLabel = new System.Windows.Forms.Label();
		this.currentUsageTitleLabel = new System.Windows.Forms.Label();
		this.currentUsageValueLabel = new System.Windows.Forms.Label();
		this.remainingRateTitleLabel = new System.Windows.Forms.Label();
		this.remainingRateValueLabel = new System.Windows.Forms.Label();
		this.nextResetTitleLabel = new System.Windows.Forms.Label();
		this.nextResetValueLabel = new System.Windows.Forms.Label();
		this.nextResetRemainingTitleLabel = new System.Windows.Forms.Label();
		this.nextResetRemainingValueLabel = new System.Windows.Forms.Label();
		this.resetCreditCountTitleLabel = new System.Windows.Forms.Label();
		this.resetCreditCountValueLabel = new System.Windows.Forms.Label();
		this.nearestCreditExpiryTitleLabel = new System.Windows.Forms.Label();
		this.nearestCreditExpiryValueLabel = new System.Windows.Forms.Label();
		this.mainTabControl = new UiTabControl();
		this.tasksTabPage = new System.Windows.Forms.TabPage();
		this.usageTabPage = new System.Windows.Forms.TabPage();
		this.diagnosticsTabPage = new System.Windows.Forms.TabPage();
		this.tasksLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
		this.tasksFilterPanel = new System.Windows.Forms.FlowLayoutPanel();
		this.taskFilterTitleLabel = new System.Windows.Forms.Label();
		this.tasksDataGridView = new System.Windows.Forms.DataGridView();
		this.usageLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
		this.usageSummaryGroupBox = new UiCardGroupBox();
		this.usageSummaryTableLayout = new System.Windows.Forms.TableLayoutPanel();
		this.lifetimeTitleLabel = new System.Windows.Forms.Label();
		this.lifetimeValueLabel = new System.Windows.Forms.Label();
		this.todayTitleLabel = new System.Windows.Forms.Label();
		this.todayValueLabel = new System.Windows.Forms.Label();
		this.lastSevenDaysTitleLabel = new System.Windows.Forms.Label();
		this.lastSevenDaysValueLabel = new System.Windows.Forms.Label();
		this.peakTitleLabel = new System.Windows.Forms.Label();
		this.peakValueLabel = new System.Windows.Forms.Label();
		this.longestRunningTitleLabel = new System.Windows.Forms.Label();
		this.longestRunningValueLabel = new System.Windows.Forms.Label();
		this.currentStreakTitleLabel = new System.Windows.Forms.Label();
		this.currentStreakValueLabel = new System.Windows.Forms.Label();
		this.longestStreakTitleLabel = new System.Windows.Forms.Label();
		this.longestStreakValueLabel = new System.Windows.Forms.Label();
		this.usageDetailsSplitContainer = new System.Windows.Forms.SplitContainer();
		this.dailyUsageSplitContainer = new System.Windows.Forms.SplitContainer();
		this.dailyBucketsGroupBox = new UiCardGroupBox();
		this.dailyBucketsDataGridView = new System.Windows.Forms.DataGridView();
		this.dailyUsageChartGroupBox = new UiCardGroupBox();
		this.dailyUsageChartPanel = new System.Windows.Forms.Panel();
		this.rateLimitLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
		this.rateLimitSummaryPanel = new System.Windows.Forms.FlowLayoutPanel();
		this.usageResetCreditsTitleLabel = new System.Windows.Forms.Label();
		this.usageResetCreditsValueLabel = new System.Windows.Forms.Label();
		this.usageNearestExpiryTitleLabel = new System.Windows.Forms.Label();
		this.usageNearestExpiryValueLabel = new System.Windows.Forms.Label();
		this.usageCreditNoteLabel = new System.Windows.Forms.Label();
		this.rateLimitsGroupBox = new UiCardGroupBox();
		this.rateLimitsDataGridView = new System.Windows.Forms.DataGridView();
		this.rateLimitHintLabel = new System.Windows.Forms.Label();
		this.diagnosticsLayoutPanel = new System.Windows.Forms.TableLayoutPanel();
		this.diagnosticsSummaryGroupBox = new UiCardGroupBox();
		this.diagnosticsSummaryTableLayout = new System.Windows.Forms.TableLayoutPanel();
		this.lastSyncTitleLabel = new System.Windows.Forms.Label();
		this.lastSyncValueLabel = new System.Windows.Forms.Label();
		this.executableTitleLabel = new System.Windows.Forms.Label();
		this.executableValueLabel = new System.Windows.Forms.Label();
		this.connectionMethodTitleLabel = new System.Windows.Forms.Label();
		this.connectionMethodValueLabel = new System.Windows.Forms.Label();
		this.cloudCliTitleLabel = new System.Windows.Forms.Label();
		this.cloudCliValueLabel = new System.Windows.Forms.Label();
		this.loadedThreadsTitleLabel = new System.Windows.Forms.Label();
		this.loadedThreadsValueLabel = new System.Windows.Forms.Label();
		this.usageApiTitleLabel = new System.Windows.Forms.Label();
		this.usageApiValueLabel = new System.Windows.Forms.Label();
		this.diagnosticsErrorsGroupBox = new UiCardGroupBox();
		this.diagnosticsErrorsTableLayout = new System.Windows.Forms.TableLayoutPanel();
		this.authErrorTitleLabel = new System.Windows.Forms.Label();
		this.authErrorTextBox = new System.Windows.Forms.TextBox();
		this.jsonRpcErrorTitleLabel = new System.Windows.Forms.Label();
		this.jsonRpcErrorTextBox = new System.Windows.Forms.TextBox();
		this.stderrTitleLabel = new System.Windows.Forms.Label();
		this.stderrTextBox = new System.Windows.Forms.TextBox();
		this.diagnosticsFooterLayout = new System.Windows.Forms.TableLayoutPanel();
		this.diagnosticsNoticeLabel = new System.Windows.Forms.Label();
		this.diagnosticsButtonPanel = new System.Windows.Forms.FlowLayoutPanel();
		this.refreshButton = new System.Windows.Forms.Button();
		this.openLogFolderButton = new System.Windows.Forms.Button();
		this.countdownTimer = new System.Windows.Forms.Timer(this.components);
		this.rootLayoutPanel.SuspendLayout();
		this.summaryGroupBox.SuspendLayout();
		this.summaryScrollPanel.SuspendLayout();
		this.summaryTableLayout.SuspendLayout();
		this.mainTabControl.SuspendLayout();
		this.tasksTabPage.SuspendLayout();
		this.usageTabPage.SuspendLayout();
		this.diagnosticsTabPage.SuspendLayout();
		this.tasksLayoutPanel.SuspendLayout();
		this.tasksFilterPanel.SuspendLayout();
		((System.ComponentModel.ISupportInitialize)this.tasksDataGridView).BeginInit();
		this.usageLayoutPanel.SuspendLayout();
		this.usageSummaryGroupBox.SuspendLayout();
		this.usageSummaryTableLayout.SuspendLayout();
		((System.ComponentModel.ISupportInitialize)this.usageDetailsSplitContainer).BeginInit();
		this.usageDetailsSplitContainer.Panel1.SuspendLayout();
		this.usageDetailsSplitContainer.Panel2.SuspendLayout();
		this.usageDetailsSplitContainer.SuspendLayout();
		((System.ComponentModel.ISupportInitialize)this.dailyUsageSplitContainer).BeginInit();
		this.dailyUsageSplitContainer.Panel1.SuspendLayout();
		this.dailyUsageSplitContainer.Panel2.SuspendLayout();
		this.dailyUsageSplitContainer.SuspendLayout();
		this.dailyBucketsGroupBox.SuspendLayout();
		((System.ComponentModel.ISupportInitialize)this.dailyBucketsDataGridView).BeginInit();
		this.dailyUsageChartGroupBox.SuspendLayout();
		this.rateLimitLayoutPanel.SuspendLayout();
		this.rateLimitSummaryPanel.SuspendLayout();
		this.rateLimitsGroupBox.SuspendLayout();
		((System.ComponentModel.ISupportInitialize)this.rateLimitsDataGridView).BeginInit();
		this.diagnosticsLayoutPanel.SuspendLayout();
		this.diagnosticsSummaryGroupBox.SuspendLayout();
		this.diagnosticsSummaryTableLayout.SuspendLayout();
		this.diagnosticsErrorsGroupBox.SuspendLayout();
		this.diagnosticsErrorsTableLayout.SuspendLayout();
		this.diagnosticsFooterLayout.SuspendLayout();
		this.diagnosticsButtonPanel.SuspendLayout();
		base.SuspendLayout();
		this.rootLayoutPanel.ColumnCount = 1;
		this.rootLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.rootLayoutPanel.Controls.Add(this.summaryGroupBox, 0, 0);
		this.rootLayoutPanel.Controls.Add(this.mainTabControl, 0, 1);
		this.rootLayoutPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.rootLayoutPanel.Location = new System.Drawing.Point(0, 0);
		this.rootLayoutPanel.Margin = new System.Windows.Forms.Padding(0);
		this.rootLayoutPanel.RowCount = 2;
		this.rootLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 220f));
		this.rootLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.rootLayoutPanel.Size = new System.Drawing.Size(1200, 700);
		this.rootLayoutPanel.TabIndex = 0;
		this.summaryGroupBox.Controls.Add(this.summaryScrollPanel);
		this.summaryGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.summaryGroupBox.Location = new System.Drawing.Point(12, 10);
		this.summaryGroupBox.Margin = new System.Windows.Forms.Padding(12, 10, 12, 10);
		this.summaryGroupBox.Name = "summaryGroupBox";
		this.summaryGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.summaryGroupBox.Size = new System.Drawing.Size(1176, 200);
		this.summaryGroupBox.TabIndex = 0;
		this.summaryGroupBox.TabStop = false;
		this.summaryGroupBox.Text = "관제 요약";
		this.summaryScrollPanel.AutoScroll = true;
		this.summaryScrollPanel.Controls.Add(this.summaryTableLayout);
		this.summaryScrollPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.summaryScrollPanel.Location = new System.Drawing.Point(8, 24);
		this.summaryScrollPanel.Name = "summaryScrollPanel";
		this.summaryScrollPanel.Size = new System.Drawing.Size(1160, 168);
		this.summaryScrollPanel.TabIndex = 0;
		this.summaryTableLayout.AutoSize = true;
		this.summaryTableLayout.ColumnCount = 6;
		this.summaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 120f));
		this.summaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 200f));
		this.summaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 130f));
		this.summaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 200f));
		this.summaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 170f));
		this.summaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 280f));
		this.summaryTableLayout.Controls.Add(this.connectionTitleLabel, 0, 0);
		this.summaryTableLayout.Controls.Add(this.connectionValueLabel, 1, 0);
		this.summaryTableLayout.Controls.Add(this.authTitleLabel, 2, 0);
		this.summaryTableLayout.Controls.Add(this.authValueLabel, 3, 0);
		this.summaryTableLayout.Controls.Add(this.planTitleLabel, 4, 0);
		this.summaryTableLayout.Controls.Add(this.planValueLabel, 5, 0);
		this.summaryTableLayout.Controls.Add(this.localTasksTitleLabel, 0, 1);
		this.summaryTableLayout.Controls.Add(this.localTasksValueLabel, 1, 1);
		this.summaryTableLayout.Controls.Add(this.runningTasksTitleLabel, 2, 1);
		this.summaryTableLayout.Controls.Add(this.runningTasksValueLabel, 3, 1);
		this.summaryTableLayout.Controls.Add(this.cloudTasksTitleLabel, 4, 1);
		this.summaryTableLayout.Controls.Add(this.cloudTasksValueLabel, 5, 1);
		this.summaryTableLayout.Controls.Add(this.waitingTasksTitleLabel, 0, 2);
		this.summaryTableLayout.Controls.Add(this.waitingTasksValueLabel, 1, 2);
		this.summaryTableLayout.Controls.Add(this.failedTasksTitleLabel, 2, 2);
		this.summaryTableLayout.Controls.Add(this.failedTasksValueLabel, 3, 2);
		this.summaryTableLayout.Controls.Add(this.currentUsageTitleLabel, 4, 2);
		this.summaryTableLayout.Controls.Add(this.currentUsageValueLabel, 5, 2);
		this.summaryTableLayout.Controls.Add(this.remainingRateTitleLabel, 0, 3);
		this.summaryTableLayout.Controls.Add(this.remainingRateValueLabel, 1, 3);
		this.summaryTableLayout.Controls.Add(this.nextResetTitleLabel, 2, 3);
		this.summaryTableLayout.Controls.Add(this.nextResetValueLabel, 3, 3);
		this.summaryTableLayout.Controls.Add(this.nextResetRemainingTitleLabel, 4, 3);
		this.summaryTableLayout.Controls.Add(this.nextResetRemainingValueLabel, 5, 3);
		this.summaryTableLayout.Controls.Add(this.resetCreditCountTitleLabel, 0, 4);
		this.summaryTableLayout.Controls.Add(this.resetCreditCountValueLabel, 1, 4);
		this.summaryTableLayout.Controls.Add(this.nearestCreditExpiryTitleLabel, 2, 4);
		this.summaryTableLayout.SetColumnSpan(this.nearestCreditExpiryTitleLabel, 2);
		this.summaryTableLayout.Controls.Add(this.nearestCreditExpiryValueLabel, 4, 4);
		this.summaryTableLayout.SetColumnSpan(this.nearestCreditExpiryValueLabel, 2);
		this.summaryTableLayout.Dock = System.Windows.Forms.DockStyle.Top;
		this.summaryTableLayout.Location = new System.Drawing.Point(0, 0);
		this.summaryTableLayout.Name = "summaryTableLayout";
		this.summaryTableLayout.RowCount = 5;
		for (int i = 0; i < 5; i++)
		{
			this.summaryTableLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 30f));
		}
		this.summaryTableLayout.Size = new System.Drawing.Size(1100, 150);
		this.summaryTableLayout.TabIndex = 0;
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.connectionTitleLabel, "Codex 연결");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.connectionValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.authTitleLabel, "인증");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.authValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.planTitleLabel, "ChatGPT 플랜");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.planValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.localTasksTitleLabel, "로컬 채팅");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.localTasksValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.runningTasksTitleLabel, "실행/최근 활동");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.runningTasksValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.waitingTasksTitleLabel, "입력/승인 대기");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.waitingTasksValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.failedTasksTitleLabel, "실패");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.failedTasksValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.cloudTasksTitleLabel, "Cloud 작업");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.cloudTasksValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.currentUsageTitleLabel, "현재 사용률");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.currentUsageValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.remainingRateTitleLabel, "잔여율");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.remainingRateValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.nextResetTitleLabel, "다음 초기화");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.nextResetValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.nextResetRemainingTitleLabel, "남은 시간");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.nextResetRemainingValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.resetCreditCountTitleLabel, "초기화권 수");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.resetCreditCountValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.nearestCreditExpiryTitleLabel, "가장 가까운 초기화권 만료");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.nearestCreditExpiryValueLabel);
		this.mainTabControl.Controls.Add(this.tasksTabPage);
		this.mainTabControl.Controls.Add(this.usageTabPage);
		this.mainTabControl.Controls.Add(this.diagnosticsTabPage);
		this.mainTabControl.Dock = System.Windows.Forms.DockStyle.Fill;
		this.mainTabControl.Location = new System.Drawing.Point(12, 230);
		this.mainTabControl.Margin = new System.Windows.Forms.Padding(12, 10, 12, 12);
		this.mainTabControl.Name = "mainTabControl";
		this.mainTabControl.SelectedIndex = 0;
		this.mainTabControl.Size = new System.Drawing.Size(1176, 458);
		this.mainTabControl.TabIndex = 1;
		this.tasksTabPage.Controls.Add(this.tasksLayoutPanel);
		this.tasksTabPage.Location = new System.Drawing.Point(4, 29);
		this.tasksTabPage.Name = "tasksTabPage";
		this.tasksTabPage.Padding = new System.Windows.Forms.Padding(8);
		this.tasksTabPage.Size = new System.Drawing.Size(1168, 425);
		this.tasksTabPage.TabIndex = 0;
		this.tasksTabPage.Text = "작업";
		this.tasksTabPage.BackColor = UiTheme.WorkspaceBackground;
		this.tasksTabPage.UseVisualStyleBackColor = false;
		this.usageTabPage.Controls.Add(this.usageLayoutPanel);
		this.usageTabPage.Location = new System.Drawing.Point(4, 29);
		this.usageTabPage.Name = "usageTabPage";
		this.usageTabPage.Padding = new System.Windows.Forms.Padding(8);
		this.usageTabPage.Size = new System.Drawing.Size(1168, 425);
		this.usageTabPage.TabIndex = 1;
		this.usageTabPage.Text = "사용량";
		this.usageTabPage.BackColor = UiTheme.WorkspaceBackground;
		this.usageTabPage.UseVisualStyleBackColor = false;
		this.diagnosticsTabPage.Controls.Add(this.diagnosticsLayoutPanel);
		this.diagnosticsTabPage.Location = new System.Drawing.Point(4, 29);
		this.diagnosticsTabPage.Name = "diagnosticsTabPage";
		this.diagnosticsTabPage.Padding = new System.Windows.Forms.Padding(8);
		this.diagnosticsTabPage.Size = new System.Drawing.Size(1168, 425);
		this.diagnosticsTabPage.TabIndex = 2;
		this.diagnosticsTabPage.Text = "진단";
		this.diagnosticsTabPage.BackColor = UiTheme.WorkspaceBackground;
		this.diagnosticsTabPage.UseVisualStyleBackColor = false;
		this.tasksLayoutPanel.ColumnCount = 1;
		this.tasksLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.tasksLayoutPanel.Controls.Add(this.tasksFilterPanel, 0, 0);
		this.tasksLayoutPanel.Controls.Add(this.tasksDataGridView, 0, 1);
		this.tasksLayoutPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.tasksLayoutPanel.Location = new System.Drawing.Point(8, 8);
		this.tasksLayoutPanel.Name = "tasksLayoutPanel";
		this.tasksLayoutPanel.RowCount = 2;
		this.tasksLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 48f));
		this.tasksLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.tasksLayoutPanel.Size = new System.Drawing.Size(1152, 409);
		this.tasksLayoutPanel.TabIndex = 0;
		this.tasksFilterPanel.Controls.Add(this.taskFilterTitleLabel);
		this.tasksFilterPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.tasksFilterPanel.FlowDirection = System.Windows.Forms.FlowDirection.LeftToRight;
		this.tasksFilterPanel.Location = new System.Drawing.Point(0, 0);
		this.tasksFilterPanel.Margin = new System.Windows.Forms.Padding(0);
		this.tasksFilterPanel.Name = "tasksFilterPanel";
		this.tasksFilterPanel.Padding = new System.Windows.Forms.Padding(0, 8, 0, 4);
		this.tasksFilterPanel.Size = new System.Drawing.Size(1152, 48);
		this.tasksFilterPanel.TabIndex = 0;
		this.tasksFilterPanel.WrapContents = false;
		this.taskFilterTitleLabel.AutoSize = true;
		this.taskFilterTitleLabel.Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
		this.taskFilterTitleLabel.Location = new System.Drawing.Point(0, 10);
		this.taskFilterTitleLabel.Margin = new System.Windows.Forms.Padding(0, 2, 12, 0);
		this.taskFilterTitleLabel.Name = "taskFilterTitleLabel";
		this.taskFilterTitleLabel.Size = new System.Drawing.Size(80, 20);
		this.taskFilterTitleLabel.TabIndex = 0;
		this.taskFilterTitleLabel.Text = "상태별 보기";
		this.tasksDataGridView.AllowUserToAddRows = false;
		this.tasksDataGridView.AllowUserToDeleteRows = false;
		this.tasksDataGridView.AllowUserToResizeRows = false;
		this.tasksDataGridView.BackgroundColor = UiTheme.Surface;
		this.tasksDataGridView.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
		this.tasksDataGridView.Dock = System.Windows.Forms.DockStyle.Fill;
		this.tasksDataGridView.Location = new System.Drawing.Point(0, 48);
		this.tasksDataGridView.Margin = new System.Windows.Forms.Padding(0);
		this.tasksDataGridView.MultiSelect = false;
		this.tasksDataGridView.Name = "tasksDataGridView";
		this.tasksDataGridView.ReadOnly = true;
		this.tasksDataGridView.RowHeadersVisible = false;
		this.tasksDataGridView.RowTemplate.Height = 28;
		this.tasksDataGridView.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
		this.tasksDataGridView.Size = new System.Drawing.Size(1152, 361);
		this.tasksDataGridView.TabIndex = 1;
		this.usageLayoutPanel.ColumnCount = 1;
		this.usageLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.usageLayoutPanel.Controls.Add(this.usageSummaryGroupBox, 0, 0);
		this.usageLayoutPanel.Controls.Add(this.usageDetailsSplitContainer, 0, 1);
		this.usageLayoutPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.usageLayoutPanel.Location = new System.Drawing.Point(8, 8);
		this.usageLayoutPanel.Name = "usageLayoutPanel";
		this.usageLayoutPanel.RowCount = 2;
		this.usageLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 150f));
		this.usageLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.usageLayoutPanel.Size = new System.Drawing.Size(1152, 409);
		this.usageLayoutPanel.TabIndex = 0;
		this.usageSummaryGroupBox.Controls.Add(this.usageSummaryTableLayout);
		this.usageSummaryGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.usageSummaryGroupBox.Location = new System.Drawing.Point(0, 0);
		this.usageSummaryGroupBox.Margin = new System.Windows.Forms.Padding(0, 0, 0, 8);
		this.usageSummaryGroupBox.Name = "usageSummaryGroupBox";
		this.usageSummaryGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.usageSummaryGroupBox.Size = new System.Drawing.Size(1152, 142);
		this.usageSummaryGroupBox.TabIndex = 0;
		this.usageSummaryGroupBox.TabStop = false;
		this.usageSummaryGroupBox.Text = "사용량 요약";
		this.usageSummaryTableLayout.ColumnCount = 4;
		this.usageSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 140f));
		this.usageSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50f));
		this.usageSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 140f));
		this.usageSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50f));
		this.usageSummaryTableLayout.Controls.Add(this.lifetimeTitleLabel, 0, 0);
		this.usageSummaryTableLayout.Controls.Add(this.lifetimeValueLabel, 1, 0);
		this.usageSummaryTableLayout.Controls.Add(this.todayTitleLabel, 2, 0);
		this.usageSummaryTableLayout.Controls.Add(this.todayValueLabel, 3, 0);
		this.usageSummaryTableLayout.Controls.Add(this.lastSevenDaysTitleLabel, 0, 1);
		this.usageSummaryTableLayout.Controls.Add(this.lastSevenDaysValueLabel, 1, 1);
		this.usageSummaryTableLayout.Controls.Add(this.peakTitleLabel, 2, 1);
		this.usageSummaryTableLayout.Controls.Add(this.peakValueLabel, 3, 1);
		this.usageSummaryTableLayout.Controls.Add(this.longestRunningTitleLabel, 0, 2);
		this.usageSummaryTableLayout.Controls.Add(this.longestRunningValueLabel, 1, 2);
		this.usageSummaryTableLayout.Controls.Add(this.currentStreakTitleLabel, 2, 2);
		this.usageSummaryTableLayout.Controls.Add(this.currentStreakValueLabel, 3, 2);
		this.usageSummaryTableLayout.Controls.Add(this.longestStreakTitleLabel, 0, 3);
		this.usageSummaryTableLayout.Controls.Add(this.longestStreakValueLabel, 1, 3);
		this.usageSummaryTableLayout.Dock = System.Windows.Forms.DockStyle.Fill;
		this.usageSummaryTableLayout.Location = new System.Drawing.Point(8, 24);
		this.usageSummaryTableLayout.Name = "usageSummaryTableLayout";
		this.usageSummaryTableLayout.RowCount = 4;
		for (int j = 0; j < 4; j++)
		{
			this.usageSummaryTableLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25f));
		}
		this.usageSummaryTableLayout.Size = new System.Drawing.Size(1136, 110);
		this.usageSummaryTableLayout.TabIndex = 0;
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.lifetimeTitleLabel, "Lifetime");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.lifetimeValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.todayTitleLabel, "오늘");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.todayValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.lastSevenDaysTitleLabel, "최근 7일");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.lastSevenDaysValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.peakTitleLabel, "Peak");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.peakValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.longestRunningTitleLabel, "Longest Running");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.longestRunningValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.currentStreakTitleLabel, "현재 연속");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.currentStreakValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.longestStreakTitleLabel, "최장 연속");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.longestStreakValueLabel);
		this.usageDetailsSplitContainer.Dock = System.Windows.Forms.DockStyle.Fill;
		this.usageDetailsSplitContainer.Location = new System.Drawing.Point(0, 150);
		this.usageDetailsSplitContainer.Margin = new System.Windows.Forms.Padding(0);
		this.usageDetailsSplitContainer.Name = "usageDetailsSplitContainer";
		this.usageDetailsSplitContainer.Orientation = System.Windows.Forms.Orientation.Horizontal;
		this.usageDetailsSplitContainer.Panel1.Controls.Add(this.dailyUsageSplitContainer);
		this.usageDetailsSplitContainer.Panel2.Controls.Add(this.rateLimitLayoutPanel);
		this.usageDetailsSplitContainer.Size = new System.Drawing.Size(1152, 259);
		this.usageDetailsSplitContainer.SplitterDistance = 100;
		this.usageDetailsSplitContainer.TabIndex = 1;
		this.dailyUsageSplitContainer.Dock = System.Windows.Forms.DockStyle.Fill;
		this.dailyUsageSplitContainer.Location = new System.Drawing.Point(0, 0);
		this.dailyUsageSplitContainer.Name = "dailyUsageSplitContainer";
		this.dailyUsageSplitContainer.Panel1.Controls.Add(this.dailyBucketsGroupBox);
		this.dailyUsageSplitContainer.Panel2.Controls.Add(this.dailyUsageChartGroupBox);
		this.dailyUsageSplitContainer.Size = new System.Drawing.Size(1152, 130);
		this.dailyUsageSplitContainer.SplitterDistance = 420;
		this.dailyUsageSplitContainer.TabIndex = 0;
		this.dailyBucketsGroupBox.Controls.Add(this.dailyBucketsDataGridView);
		this.dailyBucketsGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.dailyBucketsGroupBox.Location = new System.Drawing.Point(0, 0);
		this.dailyBucketsGroupBox.Name = "dailyBucketsGroupBox";
		this.dailyBucketsGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.dailyBucketsGroupBox.Size = new System.Drawing.Size(420, 130);
		this.dailyBucketsGroupBox.TabIndex = 0;
		this.dailyBucketsGroupBox.TabStop = false;
		this.dailyBucketsGroupBox.Text = "일별 버킷";
		this.dailyBucketsDataGridView.AllowUserToAddRows = false;
		this.dailyBucketsDataGridView.AllowUserToDeleteRows = false;
		this.dailyBucketsDataGridView.AllowUserToResizeRows = false;
		this.dailyBucketsDataGridView.BackgroundColor = UiTheme.Surface;
		this.dailyBucketsDataGridView.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
		this.dailyBucketsDataGridView.Dock = System.Windows.Forms.DockStyle.Fill;
		this.dailyBucketsDataGridView.Location = new System.Drawing.Point(8, 24);
		this.dailyBucketsDataGridView.MultiSelect = false;
		this.dailyBucketsDataGridView.Name = "dailyBucketsDataGridView";
		this.dailyBucketsDataGridView.ReadOnly = true;
		this.dailyBucketsDataGridView.RowHeadersVisible = false;
		this.dailyBucketsDataGridView.RowTemplate.Height = 28;
		this.dailyBucketsDataGridView.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
		this.dailyBucketsDataGridView.Size = new System.Drawing.Size(404, 98);
		this.dailyBucketsDataGridView.TabIndex = 0;
		this.dailyUsageChartGroupBox.Controls.Add(this.dailyUsageChartPanel);
		this.dailyUsageChartGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.dailyUsageChartGroupBox.Location = new System.Drawing.Point(0, 0);
		this.dailyUsageChartGroupBox.Name = "dailyUsageChartGroupBox";
		this.dailyUsageChartGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.dailyUsageChartGroupBox.Size = new System.Drawing.Size(728, 130);
		this.dailyUsageChartGroupBox.TabIndex = 0;
		this.dailyUsageChartGroupBox.TabStop = false;
		this.dailyUsageChartGroupBox.Text = "간단 막대";
		this.dailyUsageChartPanel.BackColor = UiTheme.Surface;
		this.dailyUsageChartPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.dailyUsageChartPanel.Location = new System.Drawing.Point(8, 24);
		this.dailyUsageChartPanel.Name = "dailyUsageChartPanel";
		this.dailyUsageChartPanel.Size = new System.Drawing.Size(712, 98);
		this.dailyUsageChartPanel.TabIndex = 0;
		this.dailyUsageChartPanel.Paint += new System.Windows.Forms.PaintEventHandler(DailyUsageChartPanel_Paint);
		this.rateLimitLayoutPanel.ColumnCount = 1;
		this.rateLimitLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.rateLimitLayoutPanel.Controls.Add(this.rateLimitSummaryPanel, 0, 0);
		this.rateLimitLayoutPanel.Controls.Add(this.rateLimitsGroupBox, 0, 1);
		this.rateLimitLayoutPanel.Controls.Add(this.rateLimitHintLabel, 0, 2);
		this.rateLimitLayoutPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.rateLimitLayoutPanel.Location = new System.Drawing.Point(0, 0);
		this.rateLimitLayoutPanel.Name = "rateLimitLayoutPanel";
		this.rateLimitLayoutPanel.RowCount = 3;
		this.rateLimitLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 42f));
		this.rateLimitLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.rateLimitLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 34f));
		this.rateLimitLayoutPanel.Size = new System.Drawing.Size(1152, 125);
		this.rateLimitLayoutPanel.TabIndex = 0;
		this.rateLimitSummaryPanel.Controls.Add(this.usageResetCreditsTitleLabel);
		this.rateLimitSummaryPanel.Controls.Add(this.usageResetCreditsValueLabel);
		this.rateLimitSummaryPanel.Controls.Add(this.usageNearestExpiryTitleLabel);
		this.rateLimitSummaryPanel.Controls.Add(this.usageNearestExpiryValueLabel);
		this.rateLimitSummaryPanel.Controls.Add(this.usageCreditNoteLabel);
		this.rateLimitSummaryPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.rateLimitSummaryPanel.Location = new System.Drawing.Point(0, 0);
		this.rateLimitSummaryPanel.Margin = new System.Windows.Forms.Padding(0);
		this.rateLimitSummaryPanel.Name = "rateLimitSummaryPanel";
		this.rateLimitSummaryPanel.Padding = new System.Windows.Forms.Padding(0, 8, 0, 0);
		this.rateLimitSummaryPanel.Size = new System.Drawing.Size(1152, 42);
		this.rateLimitSummaryPanel.TabIndex = 0;
		this.rateLimitSummaryPanel.WrapContents = false;
		this.usageResetCreditsTitleLabel.AutoSize = true;
		this.usageResetCreditsTitleLabel.Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
		this.usageResetCreditsTitleLabel.Location = new System.Drawing.Point(0, 10);
		this.usageResetCreditsTitleLabel.Margin = new System.Windows.Forms.Padding(0, 2, 8, 0);
		this.usageResetCreditsTitleLabel.Text = "초기화권 수";
		this.usageResetCreditsValueLabel.AutoSize = true;
		this.usageResetCreditsValueLabel.Location = new System.Drawing.Point(82, 10);
		this.usageResetCreditsValueLabel.Margin = new System.Windows.Forms.Padding(0, 2, 24, 0);
		this.usageResetCreditsValueLabel.Text = "정보 없음";
		this.usageNearestExpiryTitleLabel.AutoSize = true;
		this.usageNearestExpiryTitleLabel.Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
		this.usageNearestExpiryTitleLabel.Location = new System.Drawing.Point(180, 10);
		this.usageNearestExpiryTitleLabel.Margin = new System.Windows.Forms.Padding(0, 2, 8, 0);
		this.usageNearestExpiryTitleLabel.Text = "가장 가까운 초기화권 만료";
		this.usageNearestExpiryValueLabel.AutoSize = true;
		this.usageNearestExpiryValueLabel.Location = new System.Drawing.Point(300, 10);
		this.usageNearestExpiryValueLabel.Margin = new System.Windows.Forms.Padding(0, 2, 24, 0);
		this.usageNearestExpiryValueLabel.Text = "정보 없음";
		this.usageCreditNoteLabel.AutoSize = true;
		UiStyles.ApplyLabel(this.usageCreditNoteLabel, UiSemanticTextRole.Muted);
		this.usageCreditNoteLabel.Location = new System.Drawing.Point(470, 10);
		this.usageCreditNoteLabel.Margin = new System.Windows.Forms.Padding(0, 2, 0, 0);
		this.usageCreditNoteLabel.Text = "";
		this.rateLimitsGroupBox.Controls.Add(this.rateLimitsDataGridView);
		this.rateLimitsGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.rateLimitsGroupBox.Location = new System.Drawing.Point(0, 42);
		this.rateLimitsGroupBox.Margin = new System.Windows.Forms.Padding(0);
		this.rateLimitsGroupBox.Name = "rateLimitsGroupBox";
		this.rateLimitsGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.rateLimitsGroupBox.Size = new System.Drawing.Size(1152, 49);
		this.rateLimitsGroupBox.TabIndex = 1;
		this.rateLimitsGroupBox.TabStop = false;
		this.rateLimitsGroupBox.Text = "Rate Limit";
		this.rateLimitsDataGridView.AllowUserToAddRows = false;
		this.rateLimitsDataGridView.AllowUserToDeleteRows = false;
		this.rateLimitsDataGridView.AllowUserToResizeRows = false;
		this.rateLimitsDataGridView.BackgroundColor = UiTheme.Surface;
		this.rateLimitsDataGridView.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
		this.rateLimitsDataGridView.Dock = System.Windows.Forms.DockStyle.Fill;
		this.rateLimitsDataGridView.Location = new System.Drawing.Point(8, 24);
		this.rateLimitsDataGridView.MultiSelect = false;
		this.rateLimitsDataGridView.Name = "rateLimitsDataGridView";
		this.rateLimitsDataGridView.ReadOnly = true;
		this.rateLimitsDataGridView.RowHeadersVisible = false;
		this.rateLimitsDataGridView.RowTemplate.Height = 28;
		this.rateLimitsDataGridView.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
		this.rateLimitsDataGridView.Size = new System.Drawing.Size(1136, 17);
		this.rateLimitsDataGridView.TabIndex = 0;
		this.rateLimitHintLabel.Dock = System.Windows.Forms.DockStyle.Fill;
		UiStyles.ApplyLabel(this.rateLimitHintLabel, UiSemanticTextRole.Muted);
		this.rateLimitHintLabel.Location = new System.Drawing.Point(0, 91);
		this.rateLimitHintLabel.Margin = new System.Windows.Forms.Padding(0);
		this.rateLimitHintLabel.Name = "rateLimitHintLabel";
		this.rateLimitHintLabel.Size = new System.Drawing.Size(1152, 34);
		this.rateLimitHintLabel.TabIndex = 2;
		this.rateLimitHintLabel.Text = "기본 계정 한도(codex)만 표시합니다. 모델별 보조 버킷은 숨깁니다. 토큰 사용량은 계정 전체 집계이며 서브에이전트 사용분을 분리할 수 없습니다.";
		this.rateLimitHintLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
		this.diagnosticsLayoutPanel.ColumnCount = 1;
		this.diagnosticsLayoutPanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.diagnosticsLayoutPanel.Controls.Add(this.diagnosticsSummaryGroupBox, 0, 0);
		this.diagnosticsLayoutPanel.Controls.Add(this.diagnosticsErrorsGroupBox, 0, 1);
		this.diagnosticsLayoutPanel.Controls.Add(this.diagnosticsFooterLayout, 0, 2);
		this.diagnosticsLayoutPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsLayoutPanel.Location = new System.Drawing.Point(8, 8);
		this.diagnosticsLayoutPanel.Name = "diagnosticsLayoutPanel";
		this.diagnosticsLayoutPanel.RowCount = 3;
		this.diagnosticsLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 150f));
		this.diagnosticsLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.diagnosticsLayoutPanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 64f));
		this.diagnosticsLayoutPanel.Size = new System.Drawing.Size(1152, 409);
		this.diagnosticsLayoutPanel.TabIndex = 0;
		this.diagnosticsSummaryGroupBox.Controls.Add(this.diagnosticsSummaryTableLayout);
		this.diagnosticsSummaryGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsSummaryGroupBox.Location = new System.Drawing.Point(0, 0);
		this.diagnosticsSummaryGroupBox.Margin = new System.Windows.Forms.Padding(0, 0, 0, 8);
		this.diagnosticsSummaryGroupBox.Name = "diagnosticsSummaryGroupBox";
		this.diagnosticsSummaryGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.diagnosticsSummaryGroupBox.Size = new System.Drawing.Size(1152, 142);
		this.diagnosticsSummaryGroupBox.TabIndex = 0;
		this.diagnosticsSummaryGroupBox.TabStop = false;
		this.diagnosticsSummaryGroupBox.Text = "진단 요약";
		this.diagnosticsSummaryTableLayout.ColumnCount = 4;
		this.diagnosticsSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 140f));
		this.diagnosticsSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50f));
		this.diagnosticsSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 140f));
		this.diagnosticsSummaryTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 50f));
		this.diagnosticsSummaryTableLayout.Controls.Add(this.lastSyncTitleLabel, 0, 0);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.lastSyncValueLabel, 1, 0);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.executableTitleLabel, 2, 0);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.executableValueLabel, 3, 0);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.connectionMethodTitleLabel, 0, 1);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.connectionMethodValueLabel, 1, 1);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.cloudCliTitleLabel, 2, 1);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.cloudCliValueLabel, 3, 1);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.loadedThreadsTitleLabel, 0, 2);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.loadedThreadsValueLabel, 1, 2);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.usageApiTitleLabel, 2, 2);
		this.diagnosticsSummaryTableLayout.Controls.Add(this.usageApiValueLabel, 3, 2);
		this.diagnosticsSummaryTableLayout.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsSummaryTableLayout.Location = new System.Drawing.Point(8, 24);
		this.diagnosticsSummaryTableLayout.Name = "diagnosticsSummaryTableLayout";
		this.diagnosticsSummaryTableLayout.RowCount = 3;
		for (int k = 0; k < 3; k++)
		{
			this.diagnosticsSummaryTableLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 33.33333f));
		}
		this.diagnosticsSummaryTableLayout.Size = new System.Drawing.Size(1136, 110);
		this.diagnosticsSummaryTableLayout.TabIndex = 0;
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.lastSyncTitleLabel, "마지막 동기화");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.lastSyncValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.executableTitleLabel, "실행 파일 탐지");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.executableValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.connectionMethodTitleLabel, "연결 방식");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.connectionMethodValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.cloudCliTitleLabel, "Cloud CLI");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.cloudCliValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.loadedThreadsTitleLabel, "Loaded Thread Count");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.loadedThreadsValueLabel);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryTitle(this.usageApiTitleLabel, "Usage API");
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureSummaryValue(this.usageApiValueLabel);
		this.diagnosticsErrorsGroupBox.Controls.Add(this.diagnosticsErrorsTableLayout);
		this.diagnosticsErrorsGroupBox.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsErrorsGroupBox.Location = new System.Drawing.Point(0, 150);
		this.diagnosticsErrorsGroupBox.Margin = new System.Windows.Forms.Padding(0, 0, 0, 8);
		this.diagnosticsErrorsGroupBox.Name = "diagnosticsErrorsGroupBox";
		this.diagnosticsErrorsGroupBox.Padding = new System.Windows.Forms.Padding(8);
		this.diagnosticsErrorsGroupBox.Size = new System.Drawing.Size(1152, 187);
		this.diagnosticsErrorsGroupBox.TabIndex = 1;
		this.diagnosticsErrorsGroupBox.TabStop = false;
		this.diagnosticsErrorsGroupBox.Text = "오류와 stderr";
		this.diagnosticsErrorsTableLayout.ColumnCount = 2;
		this.diagnosticsErrorsTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 130f));
		this.diagnosticsErrorsTableLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.diagnosticsErrorsTableLayout.Controls.Add(this.authErrorTitleLabel, 0, 0);
		this.diagnosticsErrorsTableLayout.Controls.Add(this.authErrorTextBox, 1, 0);
		this.diagnosticsErrorsTableLayout.Controls.Add(this.jsonRpcErrorTitleLabel, 0, 1);
		this.diagnosticsErrorsTableLayout.Controls.Add(this.jsonRpcErrorTextBox, 1, 1);
		this.diagnosticsErrorsTableLayout.Controls.Add(this.stderrTitleLabel, 0, 2);
		this.diagnosticsErrorsTableLayout.Controls.Add(this.stderrTextBox, 1, 2);
		this.diagnosticsErrorsTableLayout.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsErrorsTableLayout.Location = new System.Drawing.Point(8, 24);
		this.diagnosticsErrorsTableLayout.Name = "diagnosticsErrorsTableLayout";
		this.diagnosticsErrorsTableLayout.RowCount = 3;
		this.diagnosticsErrorsTableLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 33.33333f));
		this.diagnosticsErrorsTableLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 33.33333f));
		this.diagnosticsErrorsTableLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 33.33333f));
		this.diagnosticsErrorsTableLayout.Size = new System.Drawing.Size(1136, 155);
		this.diagnosticsErrorsTableLayout.TabIndex = 0;
		this.authErrorTitleLabel.AutoSize = true;
		this.authErrorTitleLabel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.authErrorTitleLabel.Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
		this.authErrorTitleLabel.Text = "인증 오류";
		this.authErrorTitleLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
		this.jsonRpcErrorTitleLabel.AutoSize = true;
		this.jsonRpcErrorTitleLabel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.jsonRpcErrorTitleLabel.Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
		this.jsonRpcErrorTitleLabel.Text = "JSON-RPC 오류";
		this.jsonRpcErrorTitleLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
		this.stderrTitleLabel.AutoSize = true;
		this.stderrTitleLabel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.stderrTitleLabel.Font = new System.Drawing.Font("Segoe UI", 9f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point);
		this.stderrTitleLabel.Text = "stderr 요약";
		this.stderrTitleLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureReadOnlyMultilineTextBox(this.authErrorTextBox);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureReadOnlyMultilineTextBox(this.jsonRpcErrorTextBox);
		YeonsikPresence.ControlTower.Views.ControlTowerView.ConfigureReadOnlyMultilineTextBox(this.stderrTextBox);
		this.diagnosticsFooterLayout.ColumnCount = 2;
		this.diagnosticsFooterLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.diagnosticsFooterLayout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 260f));
		this.diagnosticsFooterLayout.Controls.Add(this.diagnosticsNoticeLabel, 0, 0);
		this.diagnosticsFooterLayout.Controls.Add(this.diagnosticsButtonPanel, 1, 0);
		this.diagnosticsFooterLayout.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsFooterLayout.Location = new System.Drawing.Point(0, 345);
		this.diagnosticsFooterLayout.Margin = new System.Windows.Forms.Padding(0);
		this.diagnosticsFooterLayout.Name = "diagnosticsFooterLayout";
		this.diagnosticsFooterLayout.RowCount = 1;
		this.diagnosticsFooterLayout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
		this.diagnosticsFooterLayout.Size = new System.Drawing.Size(1152, 64);
		this.diagnosticsFooterLayout.TabIndex = 2;
		this.diagnosticsNoticeLabel.Dock = System.Windows.Forms.DockStyle.Fill;
		UiStyles.ApplyLabel(this.diagnosticsNoticeLabel, UiSemanticTextRole.Muted);
		this.diagnosticsNoticeLabel.Location = new System.Drawing.Point(0, 0);
		this.diagnosticsNoticeLabel.Margin = new System.Windows.Forms.Padding(0, 0, 16, 0);
		this.diagnosticsNoticeLabel.Name = "diagnosticsNoticeLabel";
		this.diagnosticsNoticeLabel.Size = new System.Drawing.Size(876, 64);
		this.diagnosticsNoticeLabel.TabIndex = 0;
		this.diagnosticsNoticeLabel.Text = "일반 ChatGPT/예약 작업: 공식 외부 조회 미지원";
		this.diagnosticsNoticeLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
		this.diagnosticsButtonPanel.Controls.Add(this.refreshButton);
		this.diagnosticsButtonPanel.Controls.Add(this.openLogFolderButton);
		this.diagnosticsButtonPanel.Dock = System.Windows.Forms.DockStyle.Fill;
		this.diagnosticsButtonPanel.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft;
		this.diagnosticsButtonPanel.Location = new System.Drawing.Point(892, 0);
		this.diagnosticsButtonPanel.Margin = new System.Windows.Forms.Padding(0);
		this.diagnosticsButtonPanel.Name = "diagnosticsButtonPanel";
		this.diagnosticsButtonPanel.Padding = new System.Windows.Forms.Padding(0, 14, 0, 0);
		this.diagnosticsButtonPanel.Size = new System.Drawing.Size(260, 64);
		this.diagnosticsButtonPanel.TabIndex = 1;
		this.diagnosticsButtonPanel.WrapContents = false;
		this.refreshButton.AutoSize = true;
		this.refreshButton.Location = new System.Drawing.Point(152, 14);
		this.refreshButton.Margin = new System.Windows.Forms.Padding(8, 0, 0, 0);
		this.refreshButton.Name = "refreshButton";
		this.refreshButton.Size = new System.Drawing.Size(108, 32);
		this.refreshButton.TabIndex = 0;
		this.refreshButton.Text = "수동 새로고침";
		this.refreshButton.UseVisualStyleBackColor = true;
		this.refreshButton.Click += new System.EventHandler(RefreshButton_Click);
		this.openLogFolderButton.AutoSize = true;
		this.openLogFolderButton.Location = new System.Drawing.Point(44, 14);
		this.openLogFolderButton.Margin = new System.Windows.Forms.Padding(8, 0, 0, 0);
		this.openLogFolderButton.Name = "openLogFolderButton";
		this.openLogFolderButton.Size = new System.Drawing.Size(100, 32);
		this.openLogFolderButton.TabIndex = 1;
		this.openLogFolderButton.Text = "로그 폴더 열기";
		this.openLogFolderButton.UseVisualStyleBackColor = true;
		this.openLogFolderButton.Click += new System.EventHandler(OpenLogFolderButton_Click);
		this.countdownTimer.Enabled = true;
		this.countdownTimer.Interval = 1000;
		this.countdownTimer.Tick += new System.EventHandler(CountdownTimer_Tick);
		base.AutoScaleDimensions = new System.Drawing.SizeF(8f, 20f);
		base.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
		this.AutoScroll = true;
		base.Controls.Add(this.rootLayoutPanel);
		base.Margin = new System.Windows.Forms.Padding(0);
		this.MinimumSize = new System.Drawing.Size(900, 560);
		base.Name = "ControlTowerView";
		base.Size = new System.Drawing.Size(1200, 700);
		this.rootLayoutPanel.ResumeLayout(false);
		this.summaryGroupBox.ResumeLayout(false);
		this.summaryScrollPanel.ResumeLayout(false);
		this.summaryScrollPanel.PerformLayout();
		this.summaryTableLayout.ResumeLayout(false);
		this.summaryTableLayout.PerformLayout();
		this.mainTabControl.ResumeLayout(false);
		this.tasksTabPage.ResumeLayout(false);
		this.usageTabPage.ResumeLayout(false);
		this.diagnosticsTabPage.ResumeLayout(false);
		this.tasksLayoutPanel.ResumeLayout(false);
		this.tasksFilterPanel.ResumeLayout(false);
		this.tasksFilterPanel.PerformLayout();
		((System.ComponentModel.ISupportInitialize)this.tasksDataGridView).EndInit();
		this.usageLayoutPanel.ResumeLayout(false);
		this.usageSummaryGroupBox.ResumeLayout(false);
		this.usageSummaryTableLayout.ResumeLayout(false);
		this.usageSummaryTableLayout.PerformLayout();
		this.usageDetailsSplitContainer.Panel1.ResumeLayout(false);
		this.usageDetailsSplitContainer.Panel2.ResumeLayout(false);
		((System.ComponentModel.ISupportInitialize)this.usageDetailsSplitContainer).EndInit();
		this.usageDetailsSplitContainer.ResumeLayout(false);
		this.dailyUsageSplitContainer.Panel1.ResumeLayout(false);
		this.dailyUsageSplitContainer.Panel2.ResumeLayout(false);
		((System.ComponentModel.ISupportInitialize)this.dailyUsageSplitContainer).EndInit();
		this.dailyUsageSplitContainer.ResumeLayout(false);
		this.dailyBucketsGroupBox.ResumeLayout(false);
		((System.ComponentModel.ISupportInitialize)this.dailyBucketsDataGridView).EndInit();
		this.dailyUsageChartGroupBox.ResumeLayout(false);
		this.rateLimitLayoutPanel.ResumeLayout(false);
		this.rateLimitSummaryPanel.ResumeLayout(false);
		this.rateLimitSummaryPanel.PerformLayout();
		this.rateLimitsGroupBox.ResumeLayout(false);
		((System.ComponentModel.ISupportInitialize)this.rateLimitsDataGridView).EndInit();
		this.diagnosticsLayoutPanel.ResumeLayout(false);
		this.diagnosticsSummaryGroupBox.ResumeLayout(false);
		this.diagnosticsSummaryTableLayout.ResumeLayout(false);
		this.diagnosticsSummaryTableLayout.PerformLayout();
		this.diagnosticsErrorsGroupBox.ResumeLayout(false);
		this.diagnosticsErrorsTableLayout.ResumeLayout(false);
		this.diagnosticsErrorsTableLayout.PerformLayout();
		this.diagnosticsFooterLayout.ResumeLayout(false);
		this.diagnosticsButtonPanel.ResumeLayout(false);
		this.diagnosticsButtonPanel.PerformLayout();
		base.ResumeLayout(false);
	}

	private static void ConfigureSummaryTitle(Label label, string text)
	{
		label.AutoSize = true;
		label.Dock = DockStyle.Fill;
		label.Font = UiTheme.SmallSemiboldFont;
		UiStyles.ApplyLabel(label, UiSemanticTextRole.Secondary);
		label.Text = text;
		label.TextAlign = ContentAlignment.MiddleLeft;
	}

	private static void ConfigureSummaryValue(Label label)
	{
		label.AutoEllipsis = true;
		label.Dock = DockStyle.Fill;
		label.Text = "정보 없음";
		label.TextAlign = ContentAlignment.MiddleLeft;
		UiStyles.ApplyLabel(label, UiSemanticTextRole.Primary);
		label.Font = UiTheme.BodyFont;
	}

	private static void ConfigureReadOnlyMultilineTextBox(TextBox textBox)
	{
		textBox.Dock = DockStyle.Fill;
		textBox.Multiline = true;
		textBox.ReadOnly = true;
		textBox.ScrollBars = ScrollBars.Vertical;
		UiStyles.ApplyInput(textBox);
	}
}
