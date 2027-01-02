; Phoenix 2.0.101652 x64. Shared settings UI, profile-specific frame layout.
option casemap:none
CP_101652 EQU 1
EXTERN NativeCategories:BYTE, ShowPlugins:BYTE
EXTERN CategoryLoop:PROC, ReadPages:PROC, UsePages:PROC
EXTERN NativeHeading:PROC, NativeTitle:PROC, MakeString:PROC
EXTERN DrawRow:PROC, SaveClosure:PROC, BeginSubnav:PROC, DoneSubnav:PROC
EXTERN SelectRow:PROC, SelectView:PROC, NotifyPage:PROC
PUBLIC PluginPages
EXTERN DispatchPage:PROC, PageDone:PROC, RenderPlugins:PROC, RenderSettings:PROC
EXTERN BootPlugins:PROC, OnPage:PROC, GearTitle:BYTE, GearContinue:PROC
EXTERN SetRowIcon:PROC
EXTERN FinishSidebar:PROC
EXTERN PromptOpen:BYTE, RenderFrame:PROC, VersionFooter:PROC
; Phoenix is a leaf still rendered by the native PageBody dispatcher.
; Language & Time (15) now mounts its own view outside that dispatcher.
ViewRoute EQU 16
AfterGames EQU 4
GroupIndex EQU 1958h
RowPage EQU 19FFh
SelectedRow EQU 19C0h
CurrentPage EQU 614h
NextRow EQU 14E8h
FirstRow EQU 1778h
PUBLIC NextCategory, Heading, Highlight, RowTitle, ClosureTag, Subnav
PUBLIC RowClick, PageChange, PageTitle, PageBody
PUBLIC RowIcon, SidebarRows, FrameWithPrompt
EXTERN Flags:BYTE, ReplyContinue:PROC, ComposerTyping:PROC
EXTERN QuietReply:PROC, HideTyping:PROC
EXTERN ImageWheel:PROC, ZoomAtCursor:PROC, PanViewer:PROC
PUBLIC Gear, ReplyDefault, Typing, ViewerWheel
EXTERN AccountContinue:PROC, AccountReady:PROC, PresenceReady:PROC, PresenceContinue:PROC
EXTERN DirectName:PROC, ProfileName:PROC, MemberName:PROC
EXTERN RememberSettings:PROC, BannerWithBadge:PROC, BeforeTime:PROC
PUBLIC ProfileBanner, SettingsListener, ChatTime, AlternateChatTime
PUBLIC AccountPanel, Presence, DirectRow, ProfileRow, Member, AlternateMember
EXTERN Logging:BYTE, EraseCached:PROC, DeleteCaller:PROC, RetainMessage:PROC
EXTERN LocalCaller:PROC, SelfCaller:PROC, RefreshDeleted:PROC, NotifyDeletes:PROC, NotificationsDone:PROC
EXTERN MarkDeleted:PROC, MessageHighlight:PROC, MarkText:PROC, TextReady:PROC
EXTERN IsDeleted:PROC, CommandBody:PROC
PUBLIC CachedDeletion, DeletedEvents, DeletedStyle, DeletedText, NativeCommand
PUBLIC DeletedMedia, AlternateMedia, MessageReactions, TrashLabel
PUBLIC SelectionMenu, MenuReactions, MessageMenu
EXTERN NestedMediaCaller:PROC, RowCaller:PROC, RowWrapper:PROC
EXTERN RowDispatch:PROC, TimelineRowCaller:PROC, FilterMedia:PROC
EXTERN MediaReady:PROC, AlternateReady:PROC, FilterReactions:PROC
EXTERN LocalTrashTitle:PROC, TranslateTrash:PROC, TrashTitleReady:PROC
EXTERN QuickMenu:PROC, EmptyQuickMenu:PROC, SelectionSearch:PROC
EXTERN AppendLogRemoval:PROC, BuildMenu:PROC, FinishMenu:PROC
.code
include asm\navigation.inc
include asm\composer.inc
include asm\viewer.inc
include asm\message_logger.inc

; All command callbacks now share one entry. Replay its displaced prologue
; only for ordinary actions forwarded by the shared command handler.
NativeCommand PROC
    push rbp
    push r15
    push r14
    jmp CommandBody
NativeCommand ENDP

; The normal layout builds media in a child frame. The alternate layout
; does so in the row itself. RAX owns the row returned by the renderer.
DeletedMedia PROC
    lea r9, NestedMediaCaller
    cmp [rbp+848h], r9
    jne nestedReady
    mov r10, [rbp+840h]
    call ApplyFilter
nestedReady:
    mov rdx, rax
    mov r12, [rbp+6A8h]
    jmp MediaReady
DeletedMedia ENDP

AlternateMedia PROC
    mov r10, rbp
    call ApplyFilter
    test rax, rax
    setne byte ptr [rbp+0F8h]
    jmp AlternateReady
AlternateMedia ENDP

; Guard each parent frame. Previews lack the timeline's hover flag.
; Tail-call FilterMedia with 32 bytes of caller-provided home space.
ApplyFilter PROC
    mov rcx, rax
    mov rdx, [r10+1F8h]
    mov r8b, [r10+236h]
    lea r9, RowCaller
    cmp [r10+2F8h], r9
    jne FilterMedia
    mov r10, [r10+2F0h]
    lea r9, RowWrapper
    cmp [r10+18h], r9
    jne FilterMedia
    lea r9, RowDispatch
    cmp [r10+88h], r9
    jne FilterMedia
    lea r9, TimelineRowCaller
    cmp [r10+0D8h], r9
    jne FilterMedia
    mov r10, [r10+10h]
    or r8b, [r10+4230h]
    jmp FilterMedia
ApplyFilter ENDP

MessageReactions PROC
    mov r8, [rbp+2CD0h]
    jmp FilterReactions
MessageReactions ENDP

TrashLabel PROC
    lea rcx, [rbp-38h]
    mov rdx, [rsi]
    call LocalTrashTitle
    test al, al
    jnz TrashTitleReady
    mov [rsp+20h], rdi
    jmp TranslateTrash
TrashLabel ENDP

MenuReactions PROC
    test bl, bl
    jz EmptyQuickMenu
    mov rcx, [rbp+298h]
    mov rcx, [rcx+70h]
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    jnz EmptyQuickMenu
    mov al, 1
    jmp QuickMenu
MenuReactions ENDP

; Every branch reaches this test after the optional Copy group.
SelectionMenu PROC
    cmp qword ptr [rax], -1
    je MessageMenu
    mov rcx, [rbp+1010h]
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    mov rax, [rbp+1078h]
    jnz MessageMenu
    jmp SelectionSearch
SelectionMenu ENDP

; Branch before creating the ordinary menu state. R12 holds the native
; result pointer at entry, R13 at finalization. FinishMenu clears EDI
; (there is no temporary menu group to drop) and consumes the groups.
MessageMenu PROC
    mov r15, [rbp+1010h]
    mov rcx, [r15+1E8h]
    call IsDeleted
    test al, al
    mov rax, [rbp+1078h]
    jz BuildMenu
    lea rcx, [rbp+1038h]
    mov rdx, [rbp+1080h]
    mov r8, [r15+1E8h]
    call AppendLogRemoval
    mov r13, r12
    mov byte ptr [rbp+1090h], 0
    jmp FinishMenu
MessageMenu ENDP

AccountPanel PROC
    lea rcx, [rbp-58h]
    call AccountReady
    mov al, [rdi+398h]
    jmp AccountContinue
AccountPanel ENDP
Presence PROC
    mov rcx, rsi
    call PresenceReady
    mov rax, rsi
    movaps xmm6, [rbp+20h]
    jmp PresenceContinue
Presence ENDP
DirectRow PROC
    mov r9, [rbp+1608h]
    jmp DirectName
DirectRow ENDP
ProfileRow PROC
    mov r9, [r12+22E8h]
    jmp ProfileName
ProfileRow ENDP

EXTERN ModalBanner:PROC
; Use the same banner art layer for popouts and full profiles.
ProfileBanner PROC
    mov r9, [r12+22E8h]
    cmp byte ptr [rbp+0F4Ch], 1
    je ModalBanner
    jmp BannerWithBadge
ProfileBanner ENDP

; The host has already cloned its listener into the local action.
SettingsListener PROC
    mov rcx, rbx
    mov rdx, rdi
    jmp RememberSettings
SettingsListener ENDP

ChatTime PROC
    mov r8, [rbp+2B0h]
    mov r8, [r8-40h]
    jmp BeforeTime
ChatTime ENDP

AlternateChatTime PROC
    mov r8, [rbp+628h]
    mov r8, [r8+200h]
    mov rdx, rcx
    xor ecx, ecx
    jmp BeforeTime
AlternateChatTime ENDP
Member PROC
    mov r8, [rbp+6B8h]
    jmp MemberName
Member ENDP
AlternateMember PROC
    mov r8, [rbp+6C8h]
    jmp MemberName
AlternateMember ENDP

PluginPages BYTE ViewRoute, ViewRoute
GroupLabel BYTE "CordPlus"
PluginsLabel BYTE "Plugins"
SettingsLabel BYTE "Settings"
END
