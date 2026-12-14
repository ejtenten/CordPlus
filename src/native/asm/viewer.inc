; In the media viewer's wheel callback R12 and R15 point to the normalized
; vertical and horizontal deltas. Keep the existing modified gesture and
; let Phoenix apply scale, cursor position, pan limits and redraw itself.
ViewerWheel PROC
    cmp byte ptr [r13], 0
    jne zoomImage
    mov rcx, rdi
    movss xmm1, dword ptr [r15]
    movss xmm2, dword ptr [r12]
    call ImageWheel
    test al, al
    jnz zoomImage
    movss xmm0, dword ptr [rdi+4E8h]
    jmp PanViewer
zoomImage:
    movss xmm0, dword ptr [rdi+4E8h]
    jmp ZoomAtCursor
ViewerWheel ENDP
