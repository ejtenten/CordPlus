; This is the initial composer state. Discord's own mention button can
; subsequently change the choice and the message sender remains untouched.
ReplyDefault PROC
IFDEF CP_101652
    ; The following instruction consumes the last byte via R14B. Keep
    ; R13 (the previous selection) intact and publish the choice on stack.
    mov al, [r14+30h]
    mov [rbp+28h], al
    test al, al
    jz done
    cmp Flags, 0
    je done
    mov rcx, rsi
    mov rdx, [r14+28h]
    call QuietReply
    test al, al
    jz done
    mov byte ptr [rbp+28h], 0
done:
    mov al, [rbp+28h]
ELSE
    mov r13b, [r14+30h]
    cmp Flags, 0
    je normal
    test r13b, r13b
    jz normal
    ; Mid-function on an aligned stack with the caller's shadow space.
    mov rcx, rsi
    mov rdx, [r14+28h]             ; author, not the message id at +20h
    call QuietReply
    test al, al
    jz normal
    xor r13d, r13d
normal:
    mov al, [r14+31h]
ENDIF
    jmp ReplyContinue
ReplyDefault ENDP

; The two composer paths borrow the text and call a void typing notifier.
; The caller always retains ownership and releases the draft.
Typing PROC
    cmp byte ptr [Flags+1], 0
    je ComposerTyping
    ; Preserve all four register arguments. The text length and final
    ; flag stay in the original caller's stack argument slots.
    mov [rsp+08h], rcx
    mov [rsp+10h], rdx
    mov [rsp+18h], r8
    mov [rsp+20h], r9
    mov rdx, r8                     ; channel id
    sub rsp, 28h
    call HideTyping
    add rsp, 28h
    test al, al
    jnz hidden
    mov rcx, [rsp+08h]
    mov rdx, [rsp+10h]
    mov r8, [rsp+18h]
    mov r9, [rsp+20h]
    jmp ComposerTyping
hidden:
    ret
Typing ENDP
