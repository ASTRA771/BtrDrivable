using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using WTTServerCommonLib;
namespace BtrSummonItems;

public record ModMetadata : SPTarkov.Server.Core.Models.Spt.Mod.IModMetadata
{
    public string ModGuid { get; init; } = "com.astra.btrdrivable";
    public string Name { get; init; } = "BTR Summon Items";
    public string Author { get; init; } = "BtrDrivable";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0", false);
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.6", false);
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; } = new()
    {
        { "com.wtt.commonlib", new SemanticVersioning.Range("~3.0.8", false) }
    };
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}

[Injectable(TypePriority = OnLoadOrder.Preload + 5000)]
public class BtrSummonItemsMod(WTTServerCommonLib.WTTServerCommonLib wttCommon, ISptLogger<BtrSummonItemsMod> logger, TradersTable tradersTable) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            await wttCommon.CustomItemServiceExtended.CreateCustomItems(assembly, null);
            await wttCommon.CustomQuestService.CreateCustomQuests(assembly, null);
            LinkBtrOffersToQuest();
            logger.Info("[BtrSummonItems] custom BTR summon items and Reserve BTR quests registered", null);
        }
        catch (Exception e)
        {
            logger.Error("[BtrSummonItems] failed to register items/quests: " + e, e);
        }
    }

    private void LinkBtrOffersToQuest()
    {
        try
        {
            Trader? prapor = tradersTable.GetTrader((MongoId)"54cb50c76803fa8b248b4571");
            if (prapor == null)
            {
                logger.Warning("[BtrSummonItems] Prapor not found; BTR signal offers stay unlocked", null);
                return;
            }
            if (!prapor.QuestAssort.TryGetValue("success", out Dictionary<MongoId, MongoId> success) || success == null)
            {
                success = new Dictionary<MongoId, MongoId>();
                prapor.QuestAssort["success"] = success;
            }
            MongoId questId = "62b7a200b7c0f1e2a3d41002";
            success[(MongoId)"62b7a100b7c0f1e2a3d40101"] = questId;
            success[(MongoId)"62b7a100b7c0f1e2a3d40102"] = questId;
            logger.Info("[BtrSummonItems] linked BTR signal stick/flare offers to quest Tin Can - 2 (unlock on success)", null);
        }
        catch (Exception e)
        {
            logger.Error("[BtrSummonItems] failed to link BTR offers to quest: " + e, e);
        }
    }
}
