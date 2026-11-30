using Cockpit.Application;
using Cockpit.Domain;
using Cockpit.Simulator;
using Xunit;
namespace Cockpit.Unit;
public sealed class ExtendedCommandTests {
    private sealed class Journal : ICommandJournal {
        public List<CommandRecord> Records=[];
        public IReadOnlyList<CommandRecord> Read()=>Records.GroupBy(c=>c.Id).Select(g=>g.Last()).ToArray();
        public void Save(CommandRecord record)=>Records.Add(record);
    }
    private sealed class Sender : ICommandTransport {
        public bool Connected { get; set; } = true; public long ConnectionEpoch { get; set; }
        public List<(string,double)> Sends=[];
        public Task SendAsync(string key,double value){Sends.Add((key,value));return Task.CompletedTask;}
    }
    private readonly TestClock clock=new(); private readonly TelemetryStore store;
    private readonly Sender sender=new(); private readonly Journal journal=new(); private readonly CommandService service;
    public ExtendedCommandTests(){store=new(SourceKind.Simulator,clock:clock);SimulatorSource.Apply(store,"no-error");service=new(store,journal,sender,new(ExtendedControlsEnabled:true),clock);}
    private CommandRecord Prepare(string type,double value)=>service.Prepare("operator",new(Guid.NewGuid(),type,value,service.Context(type).ExpectedStateRevision));
    [Theory][InlineData("setQuietMode",3,"main/Quiet_Mode_Level","3")][InlineData("setIndoorTemperature",23,"main/Z1_Heat_Request_Temp","23")]
    [InlineData("setQuietModePriority",0,"main/Quiet_Mode_Priority","0")][InlineData("setQuietModePriority",1,"main/Quiet_Mode_Priority","1")]
    [InlineData("setHeatingRegulation",0,"main/Heating_Control","0")][InlineData("setHeatingRegulation",1,"main/Heating_Control","1")]
    [InlineData("setOperatingMode",0,"main/Operating_Mode_State","0")][InlineData("setOperatingMode",1,"main/Operating_Mode_State","1")]
    [InlineData("setOperatingMode",2,"main/Operating_Mode_State","7")][InlineData("setOperatingMode",6,"main/Operating_Mode_State","8")]
    public void ExplicitConfirmationNewReadbackAndNoReplay(string type,double value,string topic,string read){
        if(type=="setHeatingRegulation")store.Receive("main/Heating_Control",value==0?"1":"0");
        if(type=="setQuietModePriority")store.Receive("main/Quiet_Mode_Priority",value==0?"1":"0");
        var c=Prepare(type,value);Assert.Empty(sender.Sends); service.Confirm("operator",c.Id);service.Confirm("operator",c.Id);Assert.Single(sender.Sends);
        clock.Advance(10);store.Receive(topic,read);service.Tick();Assert.Equal(CommandState.ObservedMatchingState,service.Get(c.Id).State);
        Assert.Equal(double.Parse(read,System.Globalization.CultureInfo.InvariantCulture),service.Get(c.Id).ObservedValue);
        var restarted=new CommandService(store,journal,sender,new(ExtendedControlsEnabled:true),clock);restarted.Tick();Assert.Single(sender.Sends);
    }
    [Theory][InlineData("main/Z1_Sensor_Settings","0")][InlineData("main/Z1_Sensor_Settings","1")][InlineData("main/Zones_State","1")][InlineData("main/Operating_Mode_State","1")][InlineData("main/Operating_Mode_State","7")]
    public void IndoorNeedsRoomSensorActiveZoneAndHeating(string topic,string value){store.Receive(topic,value);Assert.False(service.Context("setIndoorTemperature").Available);Assert.Throws<CommandRejected>(()=>Prepare("setIndoorTemperature",23));Assert.Empty(sender.Sends);}
    [Fact] public void IndoorRetainedAndUnpairedSensorBlock(){store.Receive("main/Z1_Sensor_Settings","2",true);Assert.False(service.Context("setIndoorTemperature").Available);clock.Advance(11);store.Receive("main/Z1_Sensor_Settings","2");Assert.False(service.Context("setIndoorTemperature").Available);}
    [Fact] public void ConfigChangeBeforeConfirmDoesNotSend(){var c=Prepare("setIndoorTemperature",23);store.Receive("main/Z1_Sensor_Settings","0");Assert.Throws<CommandRejected>(()=>service.Confirm("operator",c.Id));Assert.Empty(sender.Sends);}
    [Fact] public void QuietAndModeDoNotRequireDhw(){store.Receive("main/Operating_Mode_State","0");store.Receive("main/DHW_Target_Temp","?");store.Receive("main/DHW_Heat_Delta","?");Assert.True(service.Context("setQuietMode").Available);Assert.True(service.Context("setOperatingMode").Available);Assert.False(service.Context("setDhwTemperature").Available);}
    [Theory][InlineData("setIndoorTemperature",15)][InlineData("setIndoorTemperature",29)][InlineData("setQuietMode",4)][InlineData("setQuietModePriority",-1)][InlineData("setQuietModePriority",2)][InlineData("setQuietModePriority",0.5)][InlineData("setHeatingRegulation",-1)][InlineData("setHeatingRegulation",2)][InlineData("setHeatingRegulation",0.5)][InlineData("setOperatingMode",7)][InlineData("setOperatingMode",8)][InlineData("setOperatingMode",1.5)]
    public void InvalidValuesNeverSend(string type,double value){Assert.Equal(422,Assert.Throws<CommandRejected>(()=>Prepare(type,value)).Status);Assert.Empty(sender.Sends);}
    [Fact] public void HeatingRegulationRequiresFreshOwnValueAndDetectsConflicts(){
        store.Receive("main/Heating_Control","1",true);Assert.False(service.Context("setHeatingRegulation").Available);
        store.Receive("main/Heating_Control","1");var c=Prepare("setHeatingRegulation",0);
        store.Receive("main/Heating_Control","0");Assert.Throws<CommandRejected>(()=>service.Confirm("operator",c.Id));Assert.Empty(sender.Sends);
    }
    [Fact] public void HeatingRegulationNeedsNoDhwAndRemainsOptIn(){
        store.Receive("main/Heating_Control","1");store.Receive("main/DHW_Target_Temp","?");Assert.True(service.Context("setHeatingRegulation").Available);
        Assert.Throws<CommandRejected>(()=>new CommandPolicy().Parameter("setHeatingRegulation"));
        Assert.Throws<CommandRejected>(()=>new CommandPolicy(LiveTest:true,ExtendedControlsEnabled:true).Parameter("setHeatingRegulation"));
    }
    [Fact] public void QuietModePriorityRequiresFreshOwnValueAndDetectsConflicts(){
        store.Receive("main/Quiet_Mode_Priority","1",true);Assert.False(service.Context("setQuietModePriority").Available);
        store.Receive("main/Quiet_Mode_Priority","1");var c=Prepare("setQuietModePriority",0);
        store.Receive("main/Quiet_Mode_Priority","0");Assert.Throws<CommandRejected>(()=>service.Confirm("operator",c.Id));Assert.Empty(sender.Sends);
    }
    [Fact] public void QuietModePriorityNeedsNoDhwAndRemainsOptIn(){
        store.Receive("main/Quiet_Mode_Priority","1");store.Receive("main/DHW_Target_Temp","?");Assert.True(service.Context("setQuietModePriority").Available);
        Assert.Throws<CommandRejected>(()=>new CommandPolicy().Parameter("setQuietModePriority"));
        Assert.Throws<CommandRejected>(()=>new CommandPolicy(LiveTest:true,ExtendedControlsEnabled:true).Parameter("setQuietModePriority"));
    }
    [Theory]
    [InlineData("setQuietModePriority", "main/Quiet_Mode_Priority")]
    [InlineData("setHeatingRegulation", "main/Heating_Control")]
    public void TelemetryAgingJustAfterSendWaitsForFreshMatchingReadback(string type, string topic){
        store.Receive(topic,"1"); clock.Now=clock.Now.AddSeconds(119.9);
        var c=Prepare(type,0); service.Confirm("operator",c.Id);
        clock.Now=clock.Now.AddSeconds(.2); service.Tick();
        Assert.Equal(CommandState.Sent,service.Get(c.Id).State);
        store.Receive("main/Error",Catalog.NoError); store.Receive(topic,"0");
        service.Tick(); Assert.Equal(CommandState.Sent,service.Get(c.Id).State);
        clock.Advance(10); service.Tick();
        Assert.Equal(CommandState.ObservedMatchingState,service.Get(c.Id).State);
        Assert.Equal(0d,service.Get(c.Id).ObservedValue); Assert.Single(sender.Sends);
    }
    [Theory]
    [InlineData("setQuietModePriority", "main/Quiet_Mode_Priority")]
    [InlineData("setHeatingRegulation", "main/Heating_Control")]
    public void StaleGuardCannotConfirmReadbackAndEventuallyTimesOut(string type, string topic){
        store.Receive(topic,"1"); clock.Now=clock.Now.AddSeconds(119.9);
        var c=Prepare(type,0); service.Confirm("operator",c.Id);
        clock.Now=clock.Now.AddSeconds(.2); store.Receive(topic,"0"); service.Tick();
        Assert.Equal(CommandState.Sent,service.Get(c.Id).State);
        clock.Advance(10); service.Tick();
        Assert.Equal(CommandState.Sent,service.Get(c.Id).State);
        clock.Advance(10); service.Tick();
        Assert.Equal(CommandState.TimedOut,service.Get(c.Id).State); Assert.Single(sender.Sends);
    }
    [Fact] public void TelemetryAgingBeforeConfirmationStillPreventsSend(){
        store.Receive("main/Quiet_Mode_Priority","1");
        clock.Now=clock.Now.AddSeconds(119.9); var c=Prepare("setQuietModePriority",0);
        clock.Now=clock.Now.AddSeconds(.2);
        Assert.Equal("state_unavailable",Assert.Throws<CommandRejected>(()=>service.Confirm("operator",c.Id)).Code);
        Assert.Empty(sender.Sends);
    }
    [Theory]
    [InlineData("error")][InlineData("retained")][InlineData("invalid")]
    [InlineData("reader-reconnect")][InlineData("writer-reconnect")]
    public void RealGuardChangesAfterSendStillCancelWithoutReplay(string change){
        store.Receive("main/Quiet_Mode_Priority","1"); var c=Prepare("setQuietModePriority",0); service.Confirm("operator",c.Id);
        switch(change){
            case "error": store.Receive("main/Error","H76"); break;
            case "retained": store.Receive("main/Quiet_Mode_Priority","0",true); break;
            case "invalid": store.Receive("main/Quiet_Mode_Priority","?"); break;
            case "reader-reconnect": store.SetConnection(false); store.SetConnection(true); SimulatorSource.Apply(store,"no-error"); break;
            case "writer-reconnect": sender.ConnectionEpoch++; break;
        }
        service.Tick(); Assert.Equal(CommandState.Cancelled,service.Get(c.Id).State);
        clock.Advance(10); SimulatorSource.Apply(store,"no-error"); store.Receive("main/Quiet_Mode_Priority","0"); service.Tick();
        Assert.Equal(CommandState.Cancelled,service.Get(c.Id).State); Assert.Single(sender.Sends);
    }
    [Fact] public void AutoCoolingIsSameAutoSelection(){store.Receive("main/Operating_Mode_State","7");Assert.Equal("unchanged_value",Assert.Throws<CommandRejected>(()=>Prepare("setOperatingMode",2)).Code);}
    [Fact] public void OldPoliciesDoNotEnableExtendedCommands(){Assert.Throws<CommandRejected>(()=>new CommandPolicy().Parameter("setOperatingMode"));Assert.Throws<CommandRejected>(()=>new CommandPolicy(LiveTest:true,ExtendedControlsEnabled:true).Parameter("setOperatingMode"));}
    [Theory][InlineData("setQuietModePriority")][InlineData("setHeatingRegulation")][InlineData("setQuietMode")][InlineData("setOperatingMode")][InlineData("setIndoorTemperature")]
    public void StaleOrErrorBlocks(string type){store.Receive("main/Error","H76");Assert.False(service.Context(type).Available);SimulatorSource.Apply(store,"no-error");clock.Advance(121);Assert.False(service.Context(type).Available);}
}
