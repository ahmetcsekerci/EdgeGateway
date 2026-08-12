using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Scada;

/// <summary>Builds immutable operator views exclusively from Published revision pointers.</summary>
public sealed class ScadaRuntimeService(IScadaEngineeringRepository screens, ITagRepository tags, IMonitoringService monitoring)
{
    public async Task<ScadaRuntimeScreen?> GetScreenAsync(string id, CancellationToken ct = default)
    {
        var screen=await screens.GetScreenAsync(id,ct);var revision=await screens.GetPublishedAsync(id,ct);
        if(screen is null||revision is null||screen.PublishedRevision!=revision.Revision)return null;
        return new(){Id=screen.Id,Name=screen.Name,Description=screen.Description,Type=screen.Type,CanvasWidth=screen.CanvasWidth,CanvasHeight=screen.CanvasHeight,PublishedRevision=revision.Revision,PublishedAt=screen.PublishedAt,DocumentJson=revision.DocumentJson};
    }
    public async Task<ScadaRuntimeSnapshot?> SnapshotAsync(string id,CancellationToken ct=default)
    {
        var screen=await GetScreenAsync(id,ct);if(screen is null)return null;var definitions=await tags.GetAllAsync(ct);
        var byId=definitions.ToDictionary(x=>x.TagId,StringComparer.Ordinal);var cmp=new SemanticComparer();
        var semantic=definitions.Where(x=>x.Enabled&&!string.IsNullOrWhiteSpace(x.AssetId)&&!string.IsNullOrWhiteSpace(x.SemanticRole)).GroupBy(x=>(x.AssetId!,x.SemanticRole!),cmp).ToDictionary(x=>x.Key,x=>x.OrderBy(t=>t.TagId,StringComparer.Ordinal).First(),cmp);
        var bindings=ExtractBindings(screen.DocumentJson).Select((b,i)=>Resolve(b,i,byId,semantic)).ToList();
        var latest=(await monitoring.GetLatestSnapshotsAsync(ct)).ToDictionary(x=>x.TagId,StringComparer.Ordinal);var now=DateTimeOffset.UtcNow;
        return new(){ScreenId=id,PublishedRevision=screen.PublishedRevision,GeneratedAt=now,Bindings=bindings,Values=bindings.Select(b=>Value(b,byId,latest,now)).ToList()};
    }
    private static ScadaRuntimeBinding Resolve((string? TagId,string? AssetId,string? Role)b,int i,IReadOnlyDictionary<string,TagDefinition>byId,IReadOnlyDictionary<(string,string),TagDefinition>semantic)
    {var r=new ScadaRuntimeBinding{BindingKey=$"binding:{i}",TagId=b.TagId,AssetId=b.AssetId,SemanticRole=b.Role};if(!string.IsNullOrWhiteSpace(b.TagId)&&byId.TryGetValue(b.TagId,out var d)&&d.Enabled)r.Resolved=true;else if(!string.IsNullOrWhiteSpace(b.AssetId)&&!string.IsNullOrWhiteSpace(b.Role)&&semantic.TryGetValue((b.AssetId,b.Role),out var t)){r.TagId=t.TagId;r.Resolved=true;}else r.Reason="No enabled canonical Tag resolves this binding";return r;}
    private static ScadaRuntimeValue Value(ScadaRuntimeBinding b,IReadOnlyDictionary<string,TagDefinition>defs,IReadOnlyDictionary<string,TagSnapshot>latest,DateTimeOffset now)
    {var v=new ScadaRuntimeValue{BindingKey=b.BindingKey,TagId=b.TagId};if(!b.Resolved||b.TagId is null||!defs.TryGetValue(b.TagId,out var d))return v;v.StaleAfterMs=d.StaleAfterMs??Math.Max(10_000,d.ScanRateMs*5);if(!latest.TryGetValue(b.TagId,out var s)||s.Value is null||s.Timestamp is null)return v;v.Value=s.Value;v.Quality=(int)s.Quality;v.Timestamp=s.Timestamp;v.State=now-s.Timestamp.Value>TimeSpan.FromMilliseconds(v.StaleAfterMs.Value)?"Stale":s.Quality switch{Quality.Good=>"Good",Quality.Uncertain=>"Uncertain",_=>"Bad"};return v;}
    private static List<(string?,string?,string?)> ExtractBindings(string json){var r=new List<(string?,string?,string?)>();try{using var d=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=32});Visit(d.RootElement,r);}catch(JsonException){}return r.Distinct().ToList();}
    private static void Visit(JsonElement e,List<(string?,string?,string?)>o){if(e.ValueKind==JsonValueKind.Object){string?tag=null,asset=null,role=null;foreach(var p in e.EnumerateObject()){if(p.NameEquals("tagId")&&p.Value.ValueKind==JsonValueKind.String)tag=p.Value.GetString();else if(p.NameEquals("assetId")&&p.Value.ValueKind==JsonValueKind.String)asset=p.Value.GetString();else if(p.NameEquals("semanticRole")&&p.Value.ValueKind==JsonValueKind.String)role=p.Value.GetString();Visit(p.Value,o);}if(tag is not null||(asset is not null&&role is not null))o.Add((tag,asset,role));}else if(e.ValueKind==JsonValueKind.Array)foreach(var x in e.EnumerateArray())Visit(x,o);}
    private sealed class SemanticComparer:IEqualityComparer<(string,string)>{public bool Equals((string,string)x,(string,string)y)=>StringComparer.Ordinal.Equals(x.Item1,y.Item1)&&StringComparer.OrdinalIgnoreCase.Equals(x.Item2,y.Item2);public int GetHashCode((string,string)x)=>HashCode.Combine(StringComparer.Ordinal.GetHashCode(x.Item1),StringComparer.OrdinalIgnoreCase.GetHashCode(x.Item2));}
}
