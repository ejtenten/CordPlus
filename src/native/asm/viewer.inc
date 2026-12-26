; In the media viewer's wheel callback R12 and R15 point to the normalized
; vertical and horizontal deltas. Keep the existing modified gesture and
; let Phoenix apply scale, cursor position, pan limits and redraw itself.
IFDEF CP_101989
ViewerScale EQU 55Ch
ELSEIFDEF CP_101652
ViewerScale EQU 4F8h
ELSE
ViewerScale EQU 4E8h
ENDIF
ViewerWheel PROC
    cmp byte ptr [r13], 0
    jne zoomImage
    mov rcx, rdi
    movss xmm1, dword ptr [r15]
    movss xmm2, dword ptr [r12]
    call ImageWheel
    test al, al
    jnz zoomImage
    movss xmm0, dword ptr [rdi+ViewerScale]
    jmp PanViewer
zoomImage:
    movss xmm0, dword ptr [rdi+ViewerScale]
    jmp ZoomAtCursor
ViewerWheel ENDP
