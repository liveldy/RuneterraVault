using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RuneterraVault.Core.Modular;
using RuneterraVault.Core.Services;
using RuneterraVault.Modules.Tools.Services;

namespace RuneterraVault.Modules.Tools.ViewModels;

public sealed partial class ToolsViewModel : ObservableObject, IDisposable
{
    private readonly VaultShellContext _shell;
    private readonly ToolsImageCache _imgCache;
    private bool _initialized;

    public ToolsViewModel(VaultShellContext shell)
    {
        _shell = shell;
        _imgCache = new ToolsImageCache(shell.ApiClient);
        Mixer = new S19MixerViewModel(shell, _imgCache);
        Scout = new MatchScoutViewModel(shell, _imgCache);
    }

    public S19MixerViewModel Mixer { get; }
    public MatchScoutViewModel Scout { get; }
    public ObservableCollection<ToolDescriptorDto> ToolCards { get; } = new();

    // 0 = 工具列表 (Hub), 1 = 棱彩音乐盛典调音器 (S19 Mixer), 2 = 对局辅助工具 (Match Scout)
    [ObservableProperty] private int _activeToolIndex;

    public bool IsHubVisible => ActiveToolIndex == 0;
    public bool IsMixerVisible => ActiveToolIndex == 1;
    public bool IsScoutVisible => ActiveToolIndex == 2;

    partial void OnActiveToolIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsHubVisible));
        OnPropertyChanged(nameof(IsMixerVisible));
        OnPropertyChanged(nameof(IsScoutVisible));
        if (value == 1) Mixer.RefreshThemeBindings();
        Scout.SetViewActive(value == 2);
    }

    public Task EnsureInitializedAsync() =>
        _initialized ? Task.CompletedTask : PreloadAsync(CancellationToken.None);

    public async Task PreloadAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        var listResp = await _shell.ApiClient.GetToolsListAsync(ct).ConfigureAwait(false);
        var items = listResp?.Tools ?? BuildFallbackTools();
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            ToolCards.Clear();
            foreach (var t in items) ToolCards.Add(t);
        });

        await Task.WhenAll(
            Mixer.PreloadAsync(ct),
            Scout.InitializeAsync(ct)).ConfigureAwait(false);
        _initialized = true;
    }

    [RelayCommand]
    private void SelectToolById(string? id)
    {
        ActiveToolIndex = id switch
        {
            "s19-mixer" or "1" => 1,
            "match-scout" or "2" => 2,
            _ => 0
        };
    }

    [RelayCommand]
    private void ShowHub() => ActiveToolIndex = 0;

    private static List<ToolDescriptorDto> BuildFallbackTools() =>
    [
        new()
        {
            Id = "s19-mixer",
            Name = "棱彩音乐盛典调音器",
            EnglishName = "TFT Set 19 Prismatic Tour Mixer",
            Subtitle = "云顶之弈 S19 多轨实时混音引擎",
            Description = "移植云顶之弈 S19 动态分轨系统：自由启用国风、K/DA、心之钢、五杀乐队、真实伤害等羁绊与弈子，混合播放实时分轨音频并在五声卷帘谱面同步显示。",
            Badge = "S19 真实分轨",
            SafeNotice = "云端缓存全套 S19 真实分轨，支持铜 / 银 / 金与战斗 / 备战实时无损混合与点击定位。",
            Tags = ["S19 棱彩音乐盛典", "国风 / K/DA / 心之钢", "多轨实时混音"]
        },
        new()
        {
            Id = "match-scout",
            Name = "对局辅助工具",
            EnglishName = "Live Match Scout & ELO Advisor",
            Subtitle = "官方 LCU + SGP 只读战绩分析",
            Description = "利用官方只读 LCU / SGP / LiveClient 接口在匹配选人后显示双方 10 名玩家历史战绩、本命英雄与 Akari 17 维 ELO 指数，预警高分大腿与连败波折。",
            Badge = "100% 合规只读",
            Tags = ["零内存读取", "Akari ELO 指数", "国服/全区战绩雷达"]
        }
    ];

    public void Dispose()
    {
        Mixer.Dispose();
        Scout.Dispose();
    }
}
