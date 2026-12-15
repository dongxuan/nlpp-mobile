import { common } from '@kit.AbilityKit';
import { emitter } from '@kit.BasicServicesKit';
import { fileIo as fs, fileUri, picker } from '@kit.CoreFileKit';
import { display, window } from '@kit.ArkUI';
import { APP_KEY_NAVIGATION_MARGIN, APP_KEY_SAFEAREA_RECT, Tuanjie } from 'tuanjieLib';

class WindowFold {
  width: number = 0;
  height: number = 0;
  left: number = 0;
  top: number = 0;
  right: number = 0;
  bottom: number = 0;
}

export class LovePlusHost {
  private receiver: string = '';
  private main?: window.Window;
  private context?: common.UIAbilityContext;
  private copying?: fs.TaskSignal;
  private cancelled: boolean = false;
  private selecting: boolean = false;

  attach(context: common.UIAbilityContext, stage: window.WindowStage): void {
    this.detach();
    this.context = context;
    emitter.on('nlpp.watch', this.watch);
    emitter.on('nlpp.choose', this.choose);
    emitter.on('nlpp.cancel', this.cancel);
    try {
      this.main = stage.getMainWindowSync();
      this.main.on('windowRectChange', this.publishFold);
    } catch (_) {
      console.warn('NLPP window listener unavailable');
    }
    try {
      if (display.isFoldable()) display.on('foldStatusChange', this.publishFold);
    } catch (_) {
      console.warn('NLPP fold listener unavailable');
    }
  }

  detach(): void {
    if (!this.context) return;
    this.cancel();
    emitter.off('nlpp.watch', this.watch);
    emitter.off('nlpp.choose', this.choose);
    emitter.off('nlpp.cancel', this.cancel);
    try {
      this.main?.off('windowRectChange', this.publishFold);
    } catch (_) { /* Window may already be destroyed. */ }
    try {
      if (display.isFoldable()) display.off('foldStatusChange', this.publishFold);
    } catch (_) { /* Display may have switched. */ }
    this.receiver = '';
    this.main = undefined;
    this.context = undefined;
  }

  private watch = (event: emitter.EventData): void => {
    this.receiver = event.data?.receiver as string;
    this.publishFold();
  };

  private publishFold = (): void => {
    if (!this.main || !this.receiver) return;
    const result = new WindowFold();
    try {
      const props = this.main.getWindowProperties();
      const bounds = props.windowRect;
      // The engine surface can be smaller than the containing window. Match
      // TuanjiePlayerView's pixel origin and size in the generated Index.ets.
      const safe = AppStorage.get<window.Rect>(APP_KEY_SAFEAREA_RECT);
      const margin = AppStorage.get<Margin>(APP_KEY_NAVIGATION_MARGIN);
      const ready = safe !== undefined && safe.width > 0 && safe.height > 0;
      const originX = bounds.left + (ready ? safe.left + Number(margin?.left ?? 0) : 0);
      const originY = bounds.top + (ready ? safe.top + Number(margin?.top ?? 0) : 0);
      result.width = ready ? safe.width - Number(margin?.right ?? 0) : bounds.width;
      result.height = ready ? safe.height - Number(margin?.bottom ?? 0) : bounds.height;
      if (display.isFoldable() && display.getFoldStatus() === display.FoldStatus.FOLD_STATUS_HALF_FOLDED) {
        // The panel's native axes can differ by 90 degrees from the application display.
        // Use live (rotated) coordinates before translating into the split window.
        const screen = display.getDefaultDisplaySync();
        const region = screen.getLiveCreaseRegion();
        if ((props.displayId === undefined || screen.id === props.displayId) && region.creaseRects.length > 0) {
          const crease = region.creaseRects[0];
          result.left = crease.left - originX;
          result.top = crease.top - originY;
          result.right = result.left + Math.max(1, crease.width);
          result.bottom = result.top + Math.max(1, crease.height);
        }
      }
    } catch (_) {
      // Unavailable display during a screen switch. Drop any stale hinge.
      result.width = 0;
    }
    Tuanjie.TuanjieSendMessage(this.receiver, 'OnFoldChanged', JSON.stringify(result));
  };

  private cancel = (): void => {
    this.cancelled = true;
    this.copying?.cancel();
  };

  private choose = async (event: emitter.EventData): Promise<void> => {
    if (!this.context || this.selecting) return;
    this.selecting = true;
    this.cancelled = false;
    const receiver = event.data?.receiver as string;
    const path = event.data?.path as string;
    let success = false;
    try {
      const options = new picker.DocumentSelectOptions();
      options.maxSelectNumber = 1;
      options.fileSuffixFilters = ['NLPP|.lpk,.lpcontent'];
      const uris = await new picker.DocumentViewPicker(this.context).select(options);
      if (uris.length === 0 || this.cancelled) {
        Tuanjie.TuanjieSendMessage(receiver, 'OnPackSelected', '');
        return;
      }
      this.copying = new fs.TaskSignal();
      let last = -1;
      const progress: fs.ProgressListener = (value: fs.Progress): void => {
        const mib = Math.floor(value.processedSize / 1048576);
        if (mib < last + 16) return;
        last = mib;
        Tuanjie.TuanjieSendMessage(receiver, 'OnPackCopyProgress', mib.toString());
      };
      await fs.copy(uris[0], fileUri.getUriFromPath(path), {
        copySignal: this.copying, progressListener: progress
      });
      success = !this.cancelled;
      Tuanjie.TuanjieSendMessage(receiver, 'OnPackSelected', success ? path : '');
    } catch (_) {
      Tuanjie.TuanjieSendMessage(receiver, 'OnPackError',
        this.cancelled ? '已取消导入。' : '无法读取资源包，请检查文件和剩余空间。');
    } finally {
      this.copying = undefined;
      this.selecting = false;
      if (!success) {
        try { await fs.unlink(path); } catch (_) { /* No partial copy. */ }
      }
    }
  };
}
