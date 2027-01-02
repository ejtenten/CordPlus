; Phoenix 2.0.101989 x64. Shared settings UI, profile-specific frame layout.
option casemap:none
CP_101652 EQU 1
CP_101989 EQU 1
EXTERN NativeCategories:BYTE, ShowPlugins:BYTE
EXTERN CategoryLoop:PROC, ReadPages:PROC, UsePages:PROC
EXTERN NativeHeading:PROC, NativeTitle:PROC, MakeString:PROC
EXTERN DrawRow:PROC, SaveClosure:PROC, BeginSubnav:PROC, DoneSubnav:PROC
EXTERN SelectRow:PROC, SelectView:PROC, NotifyPage:PROC
EXTERN RowMatchResult:PROC, CheckSubsection:PROC
PUBLIC MatchRow, MatchSubsection
PUBLIC PluginPages
EXTERN DispatchPage:PROC, PageDone:PROC, RenderPlugins:PROC, RenderSettings:PROC
EXTERN BootPlugins:PROC, OnPage:PROC, GearTitle:BYTE, GearContinue:PROC
EXTERN SetRowIcon:PROC
EXTERN FinishSidebar:PROC
EXTERN PromptOpen:BYTE, RenderFrame:PROC, VersionFooter:PROC
; Route 12 passes the native visibility filter even without feature flags
; and renders inside PageBody. Its original row keeps discriminator zero.
ViewRoute EQU 12
AfterGames EQU 4
GroupIndex EQU 1C88h
RowPage EQU 1DA3h
CurrentPage EQU 3E8h
NextRow EQU 1898h
FirstRow EQU 1C20h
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
PUBLIC AccountPanel, Presence, DirectRow, ProfileRow, Member, MemberSecond, AlternateMember
EXTERN Logging:BYTE, EraseCached:PROC, DeleteCaller:PROC, RetainMessage:PROC
EXTERN LocalCaller:PROC, SelfCaller:PROC, RefreshDeleted:PROC, NotifyDeletes:PROC, NotificationsDone:PROC
EXTERN MarkDeleted:PROC, MessageHighlight:PROC, MarkText:PROC, TextReady:PROC
EXTERN IsDeleted:PROC, CommandBody:PROC
PUBLIC CachedDeletion, DeletedEvents, DeletedStyle, DeletedText, NativeCommand
PUBLIC AlternateMedia, MessageReactions, TrashLabel
PUBLIC SelectionMenu, MenuReactions, MessageMenu
EXTERN FilterMedia:PROC, AlternateReady:PROC, FilterReactions:PROC
EXTERN AlternateTimeTarget:PROC
EXTERN LocalTrashTitle:PROC, TranslateTrash:PROC, TrashTitleReady:PROC
EXTERN QuickMenu:PROC, EmptyQuickMenu:PROC, SelectionSearch:PROC
EXTERN AppendLogRemoval:PROC, BuildMenu:PROC, FinishMenu:PROC
.code
include asm\navigation.inc
include asm\composer.inc
include asm\viewer.inc
include asm\message_logger.inc

; A second click normally scrolls the active page. Only treat it as
; the same page when both the route and the captured CordPlus tag match.
; The native conditional branch consumes ZF and expects AL unchanged.
MatchRow PROC
    mov al, [rdi+CurrentPage]
    cmp al, ViewRoute
    jne native
    cmp al, [r15]
    jne done
    mov al, ShowPlugins
    cmp al, [r15+1]
    mov al, ViewRoute
    jmp RowMatchResult
native:
    cmp al, [r15]
done:
    jmp RowMatchResult
MatchRow ENDP

; A separate callback tries to scroll to the first subsection before
; forwarding the click. Pass the no-match sentinel only for different
; leaves of the shared route. The real target stays in the capture.
MatchSubsection PROC
    mov dl, [r12]
    mov rcx, rbx
    cmp dl, ViewRoute
    jne forward
    mov al, ShowPlugins
    cmp al, [r12+1]
    je forward
    mov dl, 0FFh
forward:
    jmp CheckSubsection
MatchSubsection ENDP

; All command callbacks now share one entry. Replay its displaced prologue
; only for ordinary actions forwarded by the shared command handler.
NativeCommand PROC
    push rbp
    push r15
    push r14
    jmp CommandBody
NativeCommand ENDP

; The two row layouts now share a single media builder.
AlternateMedia PROC
    mov rcx, rax
    mov rdx, [rbp+9F8h]
    mov r8b, [rbp+0A2Fh]
    call FilterMedia
    test rax, rax
    setne byte ptr [rbp+4D0h]
    jmp AlternateReady
AlternateMedia ENDP

MessageReactions PROC
    mov r8, rdi
    jmp FilterReactions
MessageReactions ENDP

TrashLabel PROC
    lea rcx, [rbp-38h]
    mov rdx, [rbp+0F8h]
    call LocalTrashTitle
    test al, al
    jnz TrashTitleReady
    mov [rsp+20h], rbx
    jmp TranslateTrash
TrashLabel ENDP

; The deferred popup builds the same groups from a captured message.
; RDI holds the context. The quick path reloads RDX, R8 and R9 itself.
PUBLIC PopupReactions
EXTERN PopupEmpty:PROC, PopupQuick:PROC
PopupReactions PROC
    cmp byte ptr [rdx+164h], 0
    jz PopupEmpty
    mov rcx, [rdx+80h]
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    jnz PopupEmpty
    jmp PopupQuick
PopupReactions ENDP

MenuReactions PROC
    test bl, bl
    jz EmptyQuickMenu
    mov rcx, [rbp+2A8h]
    mov rcx, [rcx+80h]
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    jnz EmptyQuickMenu
    mov al, 1
    jmp QuickMenu
MenuReactions ENDP

; Every branch reaches this test after the optional Copy group.
SelectionMenu PROC
    cmp qword ptr [rax+10h], -1
    je MessageMenu
    mov rcx, [rbp+1070h]
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    mov rax, [rbp+10F0h]
    jnz MessageMenu
    jmp SelectionSearch
SelectionMenu ENDP

; Branch before creating the ordinary menu state. R13 holds the native
; result pointer throughout. FinishMenu clears EDI
; (there is no temporary menu group to drop) and consumes the groups.
MessageMenu PROC
    mov r15, [rbp+1070h]
    mov rcx, [r15+1E8h]
    call IsDeleted
    test al, al
    mov rax, [rbp+10F0h]
    jz BuildMenu
    lea rcx, [rbp+10A8h]
    mov rdx, [rbp+10F8h]
    mov r8, [r15+1E8h]
    call AppendLogRemoval
    mov byte ptr [rbp+1108h], 0
    jmp FinishMenu
MessageMenu ENDP

AccountPanel PROC
    lea rcx, [rbp-50h]
    call AccountReady
    mov al, [rdi+540h]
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
    mov r9, [rbp+16D8h]
    jmp DirectName
DirectRow ENDP
ProfileRow PROC
    ; The profile-name Div precedes the optional badge-row-target.
    mov r9, [rbp+18F0h]
    mov r9, [r9+2660h]
    jmp ProfileName
ProfileRow ENDP

; shared_modal.rs renders a separate dialog without the GPUI header.
; R12 points to the same model used for the dialog's owner and focus.
EXTERN SharedProfileWithBadge:PROC
PUBLIC SharedProfile
SharedProfile PROC
    ; The dialog geometry precedes the width and height used for this Div.
    sub rsp, 28h
    lea rax, [rbp+0C04h]
    mov [rsp+20h], rax
    mov r9, [r12+2660h]
    call SharedProfileWithBadge
    add rsp, 28h
    ret
SharedProfile ENDP

EXTERN ModalBanner:PROC
; Use the same banner art layer for popouts and full profiles.
ProfileBanner PROC
    mov r9, [r12+2660h]
    cmp byte ptr [rbp+0F97h], 1
    je ModalBanner
    jmp BannerWithBadge
ProfileBanner ENDP

; The host has already cloned its listener into the local action.
SettingsListener PROC
    mov rcx, rbx
    mov rdx, rdi
    jmp RememberSettings
SettingsListener ENDP

; Header argument +60h holds the theme. Only use the message row in the
; verified timeline caller. Its +58h argument is the message ID, not author.
EXTERN HeaderCaller:PROC, CompactHeaderCaller:PROC
HeaderAuthor MACRO caller_sp
    LOCAL done, timeline, checkrow
    xor r8d, r8d
    lea rax, CompactHeaderCaller
    cmp [rbp+caller_sp-8], rax
    jne timeline
    ; The second builder keeps the borrowed row in saved RSI.
    mov rax, [rbp+caller_sp-38h]
    jmp checkrow
timeline:
    lea rax, HeaderCaller
    cmp [rbp+caller_sp-8], rax
    jne done
    lea rax, [rbp+caller_sp+80h]
    cmp [rbp+caller_sp-10h], rax
    jne done
    mov rax, [rax+0A48h]
checkrow:
    test rax, rax
    jz done
    mov r9, [rbp+caller_sp+58h]
    cmp [rax+1F8h], r9
    jne done
    mov r8, [rax+200h]
done:
ENDM
ChatTime PROC
    HeaderAuthor 280h
    jmp BeforeTime
ChatTime ENDP

AlternateChatTime PROC
    HeaderAuthor 6A0h
    mov rdx, rcx
    xor ecx, ecx
    jmp BeforeTime
AlternateChatTime ENDP
EXTERN ChannelMemberName:PROC
PUBLIC ChannelMember
ChannelMember PROC
    ; view_rows.rs saves the user ID from +260h, before building the avatar.
    mov r8, [rbp+758h]
    jmp ChannelMemberName
ChannelMember ENDP
MemberSecond PROC
    mov r8, [rbp+768h]
    jmp MemberName
MemberSecond ENDP
Member PROC
    mov r8, [rbp+778h]
    jmp MemberName
Member ENDP
AlternateMember PROC
    mov r8, [rbp+7A0h]
    jmp MemberName
AlternateMember ENDP

PluginPages BYTE ViewRoute, ViewRoute
GroupLabel BYTE "CordPlus"
PluginsLabel BYTE "Plugins"
SettingsLabel BYTE "Settings"
; Zero on a full match, otherwise the 1-based catalog index. Immutable per build.
PUBLIC UnavailablePlugin
UnavailablePlugin BYTE 0
END
