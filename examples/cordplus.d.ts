// Globals supplied to an isolated CordPlus community plugin. Declare the grants you use.
type PluginRow = string | {label:string,progress:number,color?:string} |
    {type:"list",options:string[],label?:string} | {type:"table",rows:string[][],label?:string} |
    {type:"section"|"text",label:string,icon?:string};
type PluginButton = {label:string, icon?:string, execute():void};
type LocalCommand = {name:string,visible?:boolean,execute(args:string):void};
type LocalShortcut = {keys:string,visible?:boolean,execute():void};
type PluginField = {label?:string,tab?:string,section?:string} & (
    {type:"slider",min:number,max:number,default:number} |
    {type:"toggle",default:boolean} | {type:"select",options:string[],default?:string} |
    {type:"text"|"color",default?:string});
type Registration<T> = Readonly<{update(change:Partial<T>):boolean,remove():boolean}>;
type TargetOptions = {targetId?:string|null,priority?:number,visible?:boolean};
type PluginBadge = TargetOptions & {label:string,icon?:string};
type PluginAction = PluginBadge & {onClick(target:{id:string}):void};
type MessagePatch = TargetOptions & {color?:string|null,stripe?:string|null,
    hideQuickReactions?:boolean,hideDelete?:boolean,hideMore?:boolean};
type ObservedId = {id:string};
type Store<T> = {get(id:string):Readonly<T>|null,current():Readonly<T>|null,list():Readonly<T>[]};
type LinkInfo = {domain:string,matchesDomain(domain:string):boolean,
    params:{keys():string[],has(key:string):boolean,remove?(key:string):void}};
type PluginWindowState = "background"|"focused"|"minimized";
type PluginEvent = {id:string|null,channelId:string|null,text:string|null,
    name:string,enabled?:boolean,available?:boolean};
declare const assets: Readonly<Record<string,string>>;
declare const api: {
    settings: Readonly<Record<string,string|number|boolean>>;
    client: {version:string,uptime():number,window():PluginWindowState,pluginCount():number};
    storage: {get<T>(key:string,fallback:T):T,set(key:string,value:unknown):void,remove(key:string):void};
    ui: {toast(message:string):void,dialog(message:string):void,addChatButton(item:PluginAction):Registration<PluginAction>,
        addBadge(place:"members"|"profile"|"direct"|"author",item:PluginBadge):Registration<PluginBadge>;
        patchMessage(item:MessagePatch):Registration<MessagePatch>;
        addButton(place:"direct"|"author"|"chat"|"header"|"sidebar"|"channels"|"members"|"message"|"profile"|"settings",item:PluginAction):Registration<PluginAction>};
    contextMenu: {add(target:"message"|"user",item:PluginAction):Registration<PluginAction>};
    timers: {sleep(seconds:number):Promise<void>,every(seconds:number,fn:()=>void):()=>void,after(seconds:number,fn:()=>void):()=>void};
    commands: {register(action:LocalCommand):Registration<LocalCommand>};
    shortcuts: {register(key:string,fn:()=>void):Registration<LocalShortcut>};
    events: {on(name:string,fn:(event:PluginEvent)=>void):()=>void, emit(name:string,value:unknown):void};
    net: {get(url:string):Promise<string>};
    builtins:Store<ObservedId & {name:string,enabled:boolean,available:boolean}>;
    messages:Store<ObservedId & {text?:string,channelId?:string,deleted?:boolean}>;
    users:Store<ObservedId>;
    channels:Store<ObservedId>;
    guilds:Store<ObservedId>;
};
declare function definePlugin(definition:{
    settings?:Record<string,PluginField>,start?():void,stop?():void,
    panel?():PluginRow[],actions?:PluginButton[]|(()=>PluginButton[]),
    interval?:number,onTick?():void,onWindowChange?(state:PluginWindowState):void,
    onPluginCountChange?(count:number):void,onBeforeLinkSend?(link:LinkInfo):void
}):void;
