; This is the initial composer state. Discord's own mention button can
; subsequently change the choice and the message sender remains untouched.
ReplyDefault PROC
    mov r13b, [r14+30h]
    cmp Flags, 0
    je normal
    xor r13d, r13d
normal:
    mov al, [r14+31h]
    jmp ReplyContinue
ReplyDefault ENDP

; The two composer paths borrow the text and call a void typing notifier.
; The caller always retains ownership and releases the draft.
Typing PROC
    cmp byte ptr [Flags+1], 0
    je ComposerTyping
    ret
Typing ENDP
