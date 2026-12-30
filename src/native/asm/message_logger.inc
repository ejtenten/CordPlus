; The owned update String is cloned before Phoenix drops the old Arc<str>.
; Both paths pass the inner Message (without its 16-byte Arc header).
PUBLIC CachedEdit, InlineEdit, EditedBody
EXTERN CommunityBody:PROC, CommunityMenu:PROC
EXTERN HistoryOn:BYTE, CloneEdit:PROC, CaptureEdit:PROC, AppendHistory:PROC, AddTime:PROC
CachedEdit PROC
    cmp HistoryOn, 0
    je CloneEdit
    mov r8, rbx
    mov r9, [rsi+180h]
    jmp CaptureEdit
CachedEdit ENDP

InlineEdit PROC
    cmp HistoryOn, 0
    je CloneEdit
    lea r8, [r12+r13]
    mov r9, [rdx+0D0h]
    jmp CaptureEdit
InlineEdit ENDP

; Full MESSAGE_UPDATE replacements bypass the String clone. At the final
; copy the accepted new Message is in RDX. The previous one is either
; the unique inner Message in RDI or the shared Arc in RSI.
PUBLIC ReplaceEdit, SharedEdit
EXTERN CaptureReplacement:PROC, memcpy:PROC
ReplaceEdit PROC
    cmp HistoryOn, 0
    je memcpy
    mov r9, rdi
    jmp CaptureReplacement
ReplaceEdit ENDP

SharedEdit PROC
    cmp HistoryOn, 0
    je memcpy
    lea r9, [rsi+10h]
    jmp CaptureReplacement
SharedEdit ENDP

; Both chat layouts attach the formatted body to a vertical Leyline node.
; R15 holds the outer Arc here, just as in DeletedText below.
EditedBody PROC
IFDEF CP_101989
    lea r8, [r13+10h]
ELSE
    lea r8, [r15+10h]
ENDIF
    jmp CommunityBody
EditedBody ENDP

; Accept the delete reducer and confirmed deletions from the local user.
; The local cache helper is also used for failed sends and our own trash
; button. Only retain through it when called by the confirmation handler.
IFDEF CP_101989
CacheReturn EQU 2C8h
ConfirmReturn EQU 3B8h
ELSE
CacheReturn EQU 588h
ConfirmReturn EQU 6F8h
ENDIF
CachedDeletion PROC
    cmp Logging, 0
    je EraseCached
    xor r8d, r8d
    lea rax, DeleteCaller
    cmp [rbp+CacheReturn], rax
    je RetainMessage
    lea rax, LocalCaller
    cmp [rbp+CacheReturn], rax
    jne EraseCached
    lea rax, SelfCaller
    cmp [rbp+ConfirmReturn], rax
    jne EraseCached
    mov r8b, 1
    jmp RetainMessage
CachedDeletion ENDP

; Inline in the reducer, using its reserved call space. RSI tracks the
; event list's length and must follow any refreshes appended for a batch.
DeletedEvents PROC
IFDEF CP_101989
    mov rcx, [rbp+888h]
    lea rdx, [rbp+840h]
    mov r8, [rbp+8B0h]
ELSE
    mov rcx, rdi
IFDEF CP_101652
    lea rdx, [rbp+8F0h]
    mov r8, [rbp+968h]
ELSE
    lea rdx, [rbp+8E0h]
    mov r8, [rbp+948h]
ENDIF
ENDIF
    call RefreshDeleted
    test al, al
    jnz NotificationsDone
IFDEF CP_101989
    mov rax, [rbp+850h]
ELSE
    mov rsi, [rdi+10h]
IFDEF CP_101652
    mov rax, [rbp+900h]
ELSE
    mov rax, [rbp+8F0h]
ENDIF
ENDIF
    jmp NotifyDeletes
DeletedEvents ENDP

DeletedStyle PROC
    sub rsp, 38h
    mov [rsp+20h], rcx
    mov [rsp+28h], rdx
IFDEF CP_101989
    lea rcx, [rdx+8]
    mov rdx, [rbp+9F8h]
ELSE
    mov rcx, rdx
IFDEF CP_101652
    mov rdx, [rbp+1F8h]
ELSE
    mov rdx, [rbx+1F8h]
ENDIF
ENDIF
    call MarkDeleted
    mov rcx, [rsp+20h]
    mov rdx, [rsp+28h]
    add rsp, 38h
    jmp MessageHighlight
DeletedStyle ENDP

DeletedText PROC
    movups xmm0, [rsi]
IFDEF CP_101989
    movaps [rbp+70h], xmm0
    mov rcx, [r13+1F8h]
    lea rdx, [rbp+70h]
ELSEIFDEF CP_101652
    movaps [rbp-30h], xmm0
    mov rcx, [r15+1F8h]
    lea rdx, [rbp-30h]
ELSE
    movaps [rbp+20h], xmm0
    mov rcx, [r15+1F8h]
    lea rdx, [rbp+20h]
ENDIF
    call MarkText
    jmp TextReady
DeletedText ENDP

IFNDEF CP_101652
; The timeline separately tracks the pointer over a row and a held-open
; toolbar. The other caller (preview) only supplies the latter. Only read
; the outer frame after checking the exact return site for this layout.
FilterRowMedia MACRO
    LOCAL ready
    mov rcx, rax
    mov rdx, [rbp+868h]
    mov r8b, [rbp+88Fh]
    lea r9, TimelineRowCaller
    cmp [rbp+998h], r9
    jne ready
    mov r9, [rbp+990h]
    or r8b, [r9+4748h]
ready:
    call FilterMedia
ENDM

DeletedMedia PROC
    FilterRowMedia
    mov rdx, rax
    mov rsi, [rbp+718h]
    jmp MediaReady
DeletedMedia ENDP

AlternateMedia PROC
    FilterRowMedia
    mov r12, rax
    test rax, rax
    jmp AlternateReady
AlternateMedia ENDP

MessageReactions PROC
    mov r8, [rbp+2C60h]
    jmp FilterReactions
MessageReactions ENDP

TrashLabel PROC
    lea rcx, [rbp-38h]
    mov rdx, [rdi]
    call LocalTrashTitle
    test al, al
    jnz TrashTitleReady
    mov [rsp+20h], rbx
    jmp TranslateTrash
TrashLabel ENDP

; Keep Copy for a selection but skip web search. Run the native
; message-data initializer so its unconditional drop remains valid.
SelectionMenu PROC
    mov rcx, [rbp+1040h]
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    jnz MessageOptions
    mov rcx, [rbp+1058h]
    jmp SelectionSearch
SelectionMenu ENDP

PUBLIC MenuReactions
EXTERN QuickMenu:PROC, EmptyQuickMenu:PROC, AppendLogRemoval:PROC
; The popup builds its quick reactions separately, before the text menu.
MenuReactions PROC
    test r12b, r12b
    jz EmptyQuickMenu
    mov rcx, [rbp+280h]
    mov rcx, [rcx+70h] ; source of the native message clone used by MessageMenu
    mov rcx, [rcx+1E8h]
    call IsDeleted
    test al, al
    jnz EmptyQuickMenu
    jmp QuickMenu
MenuReactions ENDP

MessageMenu PROC
    mov rcx, [rbp+1040h]
    mov rcx, [rcx+1E8h]
    call CommunityMenu
    test al, al
    jz ordinaryMenu
    lea rcx, [rbp+0F80h]
    mov rdx, [rbp+1068h]
    mov r8, [rbp+1040h]
    mov r8, [r8+1E8h]
    call AppendLogRemoval
    jmp FinishMenu
ordinaryMenu:
    push 4
    pop r13
    lea rdi, [rbp+368h]
    jmp BuildMenu
MessageMenu ENDP
ENDIF
