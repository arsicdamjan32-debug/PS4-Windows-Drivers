"""Preserve damage exactly and keep validated WDDM blits on SDMA1."""


def _completion(code,replace):
    # A skipped or fully clipped packet still has no work outstanding. A lost
    # fence is different: the GPU may still own its source and destination.
    start=code.index('static void WddmPresentBlit(BC250_WDDM_OBJECT* Context,')
    end=code.index('// Aggregate host-side elapsed time',start)
    code=code[:start]+'''static BOOLEAN WddmPresentBlit(BC250_WDDM_OBJECT* Context, const DXGKARG_PRESENT* Present);

'''+code[end:]
    code=replace(code,'    if (pPresent->Flags.Blt) InterlockedExchange64(&g_BltPresentAt, (LONG64)KeQueryInterruptTime());\n','')
    start=code.index('            {\n                const LONG64 t0 = (LONG64)KeQueryInterruptTime(), at =')
    end=code.index('            KeMemoryBarrier();',start)
    code=code[:start]+'''            if (!WddmPresentBlit(context, &present)) {
                // No software fence advance while a timed-out SDMA1 copy can
                // still touch either allocation. Let VidSch drive recovery.
                WddmFailSubmission(device, pSubmitCommand->SubmissionFenceId, node);
                return STATUS_SUCCESS;
            }
'''+code[end:]
    start=code.index('static void WddmPresentBlitOwned(')
    end=code.index('\n}',start)
    owned=code[start:end]
    owned=replace(owned,'static void WddmPresentBlitOwned(','''// TRUE means nonempty rows reached the GOP. A page flip has its own witness.
static BOOLEAN WddmPresentBlitOwned(''')
    owned=owned.replace('return;','return FALSE;')
    owned=replace(owned,'    BOOLEAN verbose;','    BOOLEAN verbose, wrotePost = FALSE;')
    owned=replace(owned,'                    rows = acceleratedRows;', '''                    rows = acceleratedRows;
                    wrotePost = mirror && (!duplicate || (target.Width <= screen.Width && target.Height <= screen.Height));''')
    owned=replace(owned,'            physical.QuadPart = (LONGLONG)first;', '''            if (Ps4FrameCopyUnsafe()) goto blitTimeout;
            physical.QuadPart = (LONGLONG)first;''')
    owned=replace(owned,'''                (ULONGLONG)post->PhysicAddress.QuadPart >= vram && bottom <= (LONG)post->Height)
                ok = LiverpoolFrameCopy(device,''', '''                (ULONGLONG)post->PhysicAddress.QuadPart >= vram && bottom <= (LONG)post->Height &&
                dstWidth <= post->Width && (ULONGLONG)offset + bytes <= framebufferLength) {
                ok = LiverpoolFrameCopy(device,''')
    owned=replace(owned,'            else if (ok && destinationPrimary) ok = FALSE;', '''                wrotePost = ok;
            }
            else if (ok && destinationPrimary) ok = FALSE;''')
    owned=replace(owned,'            if (ok) { rows = (UINT)(bottom - top); count = 0; }', '''            if (!ok && Ps4FrameCopyUnsafe()) goto blitTimeout;
            if (ok) { rows = (UINT)(bottom - top); count = 0; }''')
    owned=replace(owned,'''                rows += n;
                continue;
            }
        }
        for (y = top; y < bottom; y++)''', '''                if (mirror || destinationFirst == 0) wrotePost = TRUE;
                rows += n;
                continue;
            }
            if (Ps4FrameCopyUnsafe()) goto blitTimeout;
        }
        for (y = top; y < bottom; y++)''')
    owned=replace(owned,'            if (mirrorPost &&', '''            if (!destinationFirst && !toFlip && !mapFailed) wrotePost = TRUE;
            if (mirrorPost &&''')
    owned=replace(owned,'''                if (postOffset + bytes <= framebufferLength)
                    WddmCopyColorRow((UCHAR*)framebuffer + postOffset, map + src, bytes,
                        WddmRedFirst(alloc->Format));''', '''                if (postOffset + bytes <= framebufferLength) {
                    WddmCopyColorRow((UCHAR*)framebuffer + postOffset, map + src, bytes,
                        WddmRedFirst(alloc->Format));
                    wrotePost = TRUE;
                }''')
    code=code[:start]+owned+'''
    return rows && wrotePost && !mapFailed && !toFlip && device->Liverpool && LiverpoolFlipScanned() == 0;

blitTimeout:
    if (map) WddmEndBlitSource(device, map, probed);
    InterlockedIncrement(&wddm->BlitSkips);
    return FALSE;'''+code[end:]
    code=replace(code,'static void WddmPresentBlit(_In_', 'static BOOLEAN WddmPresentBlit(_In_')
    start=code.index('    {\n        const LONG64 t0 = (LONG64)KeQueryInterruptTime();\n        WddmPresentBlitOwned(')
    end=code.index('#if defined(AMDGPU_WDDM_LAB_FLAVOUR)',start)
    code=code[:start]+'''    const BOOLEAN visible = (!Context->Device->Liverpool || !Ps4FrameCopyUnsafe()) &&
                            WddmPresentBlitOwned(Context,Present);
    const BOOLEAN pending = Context->Device->Liverpool && Ps4FrameCopyUnsafe();
'''+code[end:]
    code=replace(code,'    if (passive && Context->Device->Liverpool) LiverpoolPresented(Context->Device);',
                 '    if (passive && visible && !pending) LiverpoolPresented(Context->Device);')
    return replace(code,'    Bd289BlitDepart();\n#endif\n}', '    Bd289BlitDepart();\n#endif\n    return !pending;\n}')


def apply(name,code,replace,display_only):
    if name=='liverpool_wddm.c':
        return replace(code,'BOOLEAN LiverpoolFrameCopy(','''#define PS4_BLIT_IMPLEMENTATION
#include "ps4_blit.h"

BOOLEAN LiverpoolFrameCopy(''')
    if name!='wddm.c': return code
    # Never expand a sparse update to the bounding box of whole scanlines.
    code=replace(code,'        dx == 0 && dy == 0 && count != 0 && dstPitch == alloc->Pitch &&', '''        dx == 0 && dy == 0 && count == 1 && dstPitch == alloc->Pitch &&
        Ps4FullRow(rects[0].left, rects[0].right, Present->DstRect.left, Present->DstRect.right,
                   dstWidth, alloc->Width, dstPitch) &&''')
    code=replace(code,'    LONG dx, dy;                        // destination to source offset',
                 '    LONGLONG dx, dy;                    // destination to source offset')
    code=replace(code,'    dx = Present->SrcRect.left - Present->DstRect.left;',
                 '    dx = (LONGLONG)Present->SrcRect.left - Present->DstRect.left;')
    code=replace(code,'    dy = Present->SrcRect.top - Present->DstRect.top;',
                 '    dy = (LONGLONG)Present->SrcRect.top - Present->DstRect.top;')
    code=replace(code,'''    else if (Present->DstRect.right - Present->DstRect.left != Present->SrcRect.right - Present->SrcRect.left ||
             Present->DstRect.bottom - Present->DstRect.top != Present->SrcRect.bottom - Present->SrcRect.top) why = "scaled";''',
                 '''    else if (Present->SubRectCnt && !Present->pDstSubRects) why = "missing damage";
    else if ((LONGLONG)Present->DstRect.right - Present->DstRect.left != (LONGLONG)Present->SrcRect.right - Present->SrcRect.left ||
             (LONGLONG)Present->DstRect.bottom - Present->DstRect.top != (LONGLONG)Present->SrcRect.bottom - Present->SrcRect.top) why = "scaled";''')
    code=replace(code,'dstFirst < last + 1 && first < dstLast + 1','dstFirst <= last && first <= dstLast')
    code=replace(code,'        rects = &whole;\n        count = 0;',
                 '        rects = &whole;\n        count = 1;   // no damage list means the whole destination')
    if display_only: return code
    code=replace(code,'#include "ps4_metrics.h"','#include "ps4_metrics.h"\n#include "ps4_blit.h"')
    code=replace(code,'    physical.QuadPart = (LONGLONG)first;\n    // BD-289 second form:', '''    // Skip CPU mappings for a resolved VRAM destination. Preserve the lab
    // probe and the normal mapping path for color conversions and fallbacks.
    BOOLEAN deferred = device->Liverpool && device->FullWddm && device->VramEnabled && raw[8] != 0;
#if defined(AMDGPU_WDDM_LAB_FLAVOUR)
    deferred = FALSE;
#endif
    map = NULL;
    if (!deferred) {
    physical.QuadPart = (LONGLONG)first;
    // BD-289 second form:''')
    code=replace(code,'    // Where the picture goes (2026-09-22, ADR 0011 consequences, facts M100):', '''    }
    // Where the picture goes (2026-09-22, ADR 0011 consequences, facts M100):''')
    start=code.index('    physical.QuadPart = (LONGLONG)first;',code.index('    if (!deferred) {'))
    end=code.index('\n    }\n    // Where the picture goes',start)
    code=code[:start]+''.join(('    '+line if line.strip() and not line.startswith('#') else line)
                             for line in code[start:end].splitlines(True))+code[end:]
    code=replace(code,'    if (device->VidPnFlipEnabled && device->DcnDiverged)\n    {\n        PVOID flipMap = NULL;',
                      '    if (!deferred && device->VidPnFlipEnabled && device->DcnDiverged)\n    {\n        PVOID flipMap = NULL;')
    code=replace(code,'''            WddmEndBlitSource(device, map, probed);
            return;
        }
        physical.QuadPart = (LONGLONG)dstFirst;''','''            if (map) WddmEndBlitSource(device, map, probed);
            return;
        }
        if (deferred) {
            const BOOLEAN primary = DcnTranslateCardAddress((ULONGLONG)wddm->PrimaryAddress.QuadPart,
                device->VramMcBase, (ULONGLONG)device->VramPhysical.QuadPart, device->VramLength, &primaryPhysical) &&
                primaryPhysical == dstFirst;
            const BOOLEAN mirror = primary && LiverpoolFlipScanned() == 0;
            const BOOLEAN red = WddmRedFirst(alloc->Format);
            if (red == WddmRedFirst(d->Format) && (!mirror || !red)) {
                const PS4_BLIT_SURFACE source = {first, alloc->Size, alloc->Width, alloc->Height, alloc->Pitch};
                const PS4_BLIT_SURFACE target = {dstFirst, d->Size, d->Width, d->Height, d->Pitch};
                const PS4_BLIT_SURFACE screen = {(ULONGLONG)post->PhysicAddress.QuadPart, framebufferLength,
                                                  post->Width, post->Height, post->Pitch};
                const BOOLEAN duplicate = screen.Physical == dstFirst && screen.Pitch == target.Pitch;
                ULONG acceleratedRows;
                count = Present->SubRectCnt ? Present->SubRectCnt : 1;
                if (Ps4SdmaBlit(device, &source, &target, mirror && !duplicate ? &screen : NULL,
                               &Present->SrcRect, &Present->DstRect,
                               Present->SubRectCnt ? Present->pDstSubRects : &Present->DstRect,
                               count, &acceleratedRows)) {
                    destinationFirst = dstFirst;
                    destinationPrimary = primary;
                    rows = acceleratedRows;
                    goto blitStats;
                }
            }
            physical.QuadPart = (LONGLONG)first;
            map = (const UCHAR*)DcnBlitMap(device,physical,(SIZE_T)alloc->Size,PAGE_READONLY);
            if (!map) {
                InterlockedIncrement(&wddm->BlitSkips);
                return;
            }
        }
        physical.QuadPart = (LONGLONG)dstFirst;''')
    code=replace(code,'    WddmEndBlitSource(device, map, probed);\n    InterlockedIncrement(&wddm->Blits);',
                 '    WddmEndBlitSource(device, map, probed);\nblitStats:\n    InterlockedIncrement(&wddm->Blits);')
    code=replace(code,'    else if (destinationMap == NULL || (destinationPrimary && !device->VidPnFlipEnabled))',
                 '    else if (destinationFirst == 0 || (destinationPrimary && LiverpoolFlipScanned() == 0))')
    code=replace(code,'                 destinationMap ? (destinationPrimary ?', '                 destinationFirst ? (destinationPrimary ?')
    return _completion(code,replace)
