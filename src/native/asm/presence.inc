; A completed, typed presence record. The original restores nonvolatile
; registers after the call. Reuse its caller-reserved shadow space.
Presence PROC
    mov rcx, rsi
    call PresenceReady
    mov rax, rsi
    movaps xmm6, [rbp+20h]
    jmp PresenceContinue
Presence ENDP
EXTERN PresenceContinue:PROC

Member PROC
    mov r8, [rbp+750h]
    jmp MemberName
Member ENDP
AlternateMember PROC
    mov r8, [rbp+6F0h]
    jmp MemberName
AlternateMember ENDP

; DmRowView passes the completed name (including the optional guild tag)
; into a flex row. The original DmRowItem is borrowed for this render.
DirectRow PROC
    mov r9, [rbp+1608h]
    jmp DirectName
DirectRow ENDP

; The account panel's own model, before it applies avatar fallback colors.
AccountPanel PROC
    lea rcx, [rbp-58h]
    call AccountReady
    mov al, [r14+390h]
    jmp AccountContinue
AccountPanel ENDP

; Both views use the same profile model and the avatar's UserId.
ProfileRow PROC
    mov r8, [rbp+16E0h]
    mov r8, [r8+22E0h]
    jmp ProfileName
ProfileRow ENDP
EXTERN ModalBanner:PROC
; Use the same banner art layer for popouts and full profiles.
ProfileBanner PROC
    mov r9, [rbp+0F20h]
    mov r9, [r9+22E0h]
    cmp byte ptr [rbp+0EF4h], 1
    je ModalBanner
    jmp BannerWithBadge
ProfileBanner ENDP

SettingsListener PROC
    mov r8, rdi
    jmp RememberSettings
SettingsListener ENDP

; The message row holds the author id at +200h, next to the message id
; at +1F8h. The fifth header argument points to its name color at +240h.
ChatTime PROC
    mov r8, [rbp+260h]
    mov r8, [r8-40h]
    jmp BeforeTime
ChatTime ENDP

; This header gets a copy of the color. Its caller holds the message row
; in RSI, saved in the header prologue. RCX is the timestamp itself.
AlternateChatTime PROC
    mov r8, [rbp+5A8h]
    mov r8, [r8+200h]
    mov rdx, rcx
    xor ecx, ecx
    jmp BeforeTime
AlternateChatTime ENDP
