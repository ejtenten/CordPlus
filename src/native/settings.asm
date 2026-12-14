; CordPlus - Phoenix 2.0.101321, Windows x64 only
; UI for the built-in manager. The host owns the list, scroller, controls, input,
; selection notifications and lifetime of every GPUI element.
option casemap:none

EXTERN NativeCategories:BYTE, ShowPlugins:BYTE
EXTERN CategoryLoop:PROC, ReadPages:PROC, UsePages:PROC
EXTERN NativeHeading:PROC, NativeTitle:PROC, MakeString:PROC
EXTERN DrawRow:PROC, SaveClosure:PROC, BeginSubnav:PROC, DoneSubnav:PROC
EXTERN SelectRow:PROC, SelectView:PROC, NotifyPage:PROC
EXTERN DispatchPage:PROC, PageDone:PROC, RenderPlugins:PROC, RenderSettings:PROC
EXTERN BootPlugins:PROC, OnPage:PROC, GearTitle:BYTE, GearContinue:PROC
EXTERN SetRowIcon:PROC
EXTERN FinishSidebar:PROC
EXTERN PromptOpen:BYTE, RenderFrame:PROC, VersionFooter:PROC
EXTERN Flags:BYTE, ReplyContinue:PROC, ComposerTyping:PROC
EXTERN QuietReply:PROC, HideTyping:PROC
EXTERN MemberName:PROC, PresenceReady:PROC
EXTERN DirectName:PROC
EXTERN AccountReady:PROC, AccountContinue:PROC
EXTERN ProfileName:PROC, BannerWithBadge:PROC
EXTERN RememberSettings:PROC

; A UI subview of the public, non-nested Language & Time route. Never pass
; a made-up enum value to a Phoenix switch or grow its dispatch tables.
ViewRoute EQU 15
AfterGames EQU 4
GroupIndex EQU 1930h
RowPage EQU 19D1h
SelectedRow EQU 1980h
CurrentPage EQU 65Ch
NextRow EQU 1710h
EndRows EQU 1720h

.code
PUBLIC NextCategory, Heading, Highlight, RowTitle, ClosureTag, Subnav
PUBLIC RowClick, PageChange, PageTitle, PageBody
PUBLIC Gear, RowIcon, SidebarRows
PUBLIC FrameWithPrompt
PUBLIC ReplyDefault, Typing, Presence, Member, AlternateMember
PUBLIC DirectRow
PUBLIC AccountPanel, ProfileRow, ProfileBanner, SettingsListener
PUBLIC ChatTime, AlternateChatTime
EXTERN BeforeTime:PROC
PUBLIC ViewerWheel
EXTERN ImageWheel:PROC, ZoomAtCursor:PROC, PanViewer:PROC
PUBLIC CachedDeletion, DeletedEvents, DeletedStyle
PUBLIC DeletedText, DeletedMedia, AlternateMedia, MessageReactions, MessageMenu
PUBLIC TrashLabel, SelectionMenu
EXTERN Logging:BYTE, EraseCached:PROC, DeleteCaller:PROC, RetainMessage:PROC
EXTERN LocalCaller:PROC, SelfCaller:PROC
EXTERN RefreshDeleted:PROC, NotifyDeletes:PROC, NotificationsDone:PROC
EXTERN MarkDeleted:PROC, MessageHighlight:PROC
EXTERN MarkText:PROC, TextReady:PROC, FilterMedia:PROC, MediaReady:PROC, AlternateReady:PROC
EXTERN TimelineRowCaller:PROC
EXTERN FilterReactions:PROC, IsDeleted:PROC, FinishMenu:PROC, BuildMenu:PROC
EXTERN LocalTrashTitle:PROC, TranslateTrash:PROC, TrashTitleReady:PROC
EXTERN SelectionSearch:PROC, MessageOptions:PROC

include asm\message_logger.inc
include asm\composer.inc
include asm\presence.inc
include asm\viewer.inc
include asm\navigation.inc

PluginPages BYTE ViewRoute, ViewRoute
GroupLabel BYTE "CordPlus"
PluginsLabel BYTE "Plugins"
SettingsLabel BYTE "Settings"
END
