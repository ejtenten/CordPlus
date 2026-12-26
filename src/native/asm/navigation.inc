; The account panel's gear is built on the UI thread. Installations with
; no bundled plugins omit this call site entirely.
Gear PROC
    call BootPlugins
    lea rax, GearTitle
    jmp GearContinue
Gear ENDP

; UserSettings owns the entire settings frame, independently of PageScroller.
; Forward the live view context as the fourth argument.
FrameWithPrompt PROC
IFDEF CP_101989
    mov r9, rbx
ELSEIFDEF CP_101652
    mov r9, [rbp+0CA0h]
ELSE
    mov r9, [rbp+8D0h]
ENDIF
    jmp RenderFrame
FrameWithPrompt ENDP

; The native loop has two counters, the visual group and the byte cursor in
; its six-record table. Give the extra group one iteration without advancing
; the native cursor. The regular page-list filter and destructor still run.
NextCategory PROC
IFDEF CP_101652
    ; A filtered group advances without restoring RCX.
    mov rcx, [rbp+GroupIndex]
ENDIF
    cmp rcx, AfterGames
    jne existing
IFDEF CP_101989
    cmp byte ptr [rbp+1418h], 0
ELSEIFDEF CP_101652
    cmp byte ptr [rbp+14B0h], 0
ELSE
    cmp byte ptr [rbp+1478h], 0       ; no entry in Discord's search index
ENDIF
    jne searching
    sub rsi, 40h
    lea rax, PluginPages
    mov ecx, 2
    jmp UsePages
searching:
    inc rcx
    jmp CategoryLoop
existing:
    lea rcx, NativeCategories
    jmp ReadPages
NextCategory ENDP

Heading PROC
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne NativeHeading
    mov dword ptr [rcx], 2           ; regular section header
    add rcx, 8
    lea rdx, GroupLabel
    mov r8d, 8
    jmp MakeString
Heading ENDP

; The sidebar has finished building one AnyElement per menu item.
; Pass the output vector along with the native menu iterator.
SidebarRows PROC
IFDEF CP_101652
    lea rdx, [rbp+418h]
ELSE
    lea rdx, [rbp+228h]
ENDIF
    jmp FinishSidebar
SidebarRows ENDP

; The two leaves share a native route. The new iterator advances after
; drawing, so compare the current row with the start of the two-row list.
RowTag MACRO
    LOCAL done
    xor edx, edx
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne done
    mov rdx, [rbp+NextRow]
IFDEF CP_101652
    cmp rdx, [rbp+FirstRow]
    setne dl
ELSE
    cmp rdx, [rbp+EndRows]
    sete dl
ENDIF
    inc dl
done:
ENDM

Highlight PROC
    cmp al, ViewRoute
    jne keep
    RowTag
    cmp dl, ShowPlugins
    je keep
    mov al, 0ffh                     ; no matching row in this group
keep:
IFDEF CP_101989
    mov sil, al
    mov dil, [rbp+RowPage]
ELSE
    mov byte ptr [rbp+SelectedRow], al
ENDIF
    jmp DrawRow
Highlight ENDP

; Used for both the GPUI row id and the displayed title.
RowTitle PROC
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne NativeTitle
    mov rdx, [rbp+NextRow]
IFDEF CP_101652
    cmp rdx, [rbp+FirstRow]
    jne SettingsTitle
ELSE
    cmp rdx, [rbp+EndRows]
    je SettingsTitle
ENDIF
    lea rdx, PluginsLabel
    mov r8d, 7
    jmp MakeString
RowTitle ENDP
SettingsTitle PROC
    lea rdx, SettingsLabel
    mov r8d, 8
    jmp MakeString
SettingsTitle ENDP

RowIcon PROC
    mov si, word ptr [rcx+rax*2]
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne done
IFDEF CP_101652
    mov si, 17Eh
    mov rax, [rbp+NextRow]
    cmp rax, [rbp+FirstRow]
    je done
    mov si, 22Ah
done:
IFDEF CP_101989
    mov byte ptr [rbp+1D50h], 1
ELSE
    mov byte ptr [rbp+19B4h], 1
ENDIF
ELSE
    mov si, 177h
    mov rax, [rbp+NextRow]
    cmp rax, [rbp+EndRows]
    jne done
    mov si, 223h
done:
    mov byte ptr [rbp+1972h], 1
ENDIF
    jmp SetRowIcon
RowIcon ENDP

; The 96-byte on-click capture ends in a one-byte page and seven bytes
; of padding. Store the subview discriminator alongside the page.
ClosureTag PROC
IFDEF CP_101652
    mov bl, byte ptr [rbp+RowPage]
ELSE
    mov al, byte ptr [rbp+RowPage]
ENDIF
    push rdx
    RowTag
IFDEF CP_101989
    mov byte ptr [rbp+1529h], dl
ELSEIFDEF CP_101652
    mov byte ptr [rbp+59h], dl
ELSE
    mov byte ptr [rbp+49h], dl
ENDIF
    pop rdx
    jmp SaveClosure
ClosureTag ENDP

Subnav PROC
    cmp qword ptr [rbp+GroupIndex], AfterGames
    jne existing
    ; A leaf never needs the native route's two subnav animation ids.
IFDEF CP_101989
    ; Highlight and the click handler are already built. Phoenix now
    ; expands children for a matching page OR a nonzero animation.
    ; Clear both in this row's subnav state only, not the current page.
    mov byte ptr [rbp+1D40h], 0FFh
    xorps xmm7, xmm7
ENDIF
    movaps xmm6, xmm7
    jmp DoneSubnav
existing:
    lea rax, [rbp+RowPage]
    jmp BeginSubnav
Subnav ENDP

RowClick PROC
    mov PromptOpen, 0
    mov r14b, [r12]
    lea r8, [rbp-50h]
    mov al, [r12+1]
    mov ShowPlugins, al
    test al, al
    jnz SelectView                  ; Phoenix's own page setter
    jmp SelectRow
RowClick ENDP

PageChange PROC
IFDEF CP_101989
    mov r15, rdx
    mov r14, rcx
ELSE
IFDEF CP_101652
    mov r14, rdx
ELSE
    mov r15, rdx
ENDIF
    mov rbx, rcx
ENDIF
    cmp byte ptr [rcx+CurrentPage], ViewRoute
    je done
    mov PromptOpen, 0
    mov ShowPlugins, 0
done:
    movzx ecx, byte ptr [rcx+CurrentPage]
    xor edx, edx
    cmp ShowPlugins, 0
    setne dl
    call OnPage
IFDEF CP_101989
    mov rcx, r14
    mov rdx, r15
ELSE
    mov rcx, rbx
IFDEF CP_101652
    mov rdx, r14
ELSE
    mov rdx, r15
ENDIF
ENDIF
    jmp NotifyPage
PageChange ENDP

PageTitle PROC
    cmp dl, ViewRoute
    jne NativeTitle
    cmp ShowPlugins, 2
    je SettingsTitle
    cmp ShowPlugins, 1
    jne NativeTitle
    lea rdx, PluginsLabel
    mov r8d, 7
    jmp MakeString
PageTitle ENDP

PageBody PROC
IFDEF CP_101989
    movzx eax, byte ptr [rbx+CurrentPage]
ELSEIFDEF CP_101652
    movzx eax, byte ptr [r14+CurrentPage]
ELSE
    movzx eax, byte ptr [r15+CurrentPage]
ENDIF
    cmp eax, ViewRoute
    jne DispatchPage
    cmp ShowPlugins, 0
    je DispatchPage
IFDEF CP_101989
    mov rcx, rsi
    mov rdx, r15
ELSEIFDEF CP_101652
    mov rcx, rbx
    mov rdx, r12
ELSE
    mov rcx, [rbp+5F8h]
    mov rdx, r13
ENDIF
    cmp ShowPlugins, 2
    je settings
IFDEF CP_101989
    mov r8, [rbp+280h]
ELSEIFDEF CP_101652
    mov r8, [rbp+290h]
ELSE
    mov r8, [rbp+670h]              ; this settings window
ENDIF
    call RenderPlugins
    jmp PageDone
settings:
    call RenderSettings
    jmp PageDone
PageBody ENDP
