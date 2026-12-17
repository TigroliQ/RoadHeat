"""Fit each video frame to the saved RoadHeat reference using static image features."""
import argparse
import csv
import json
import math
import os
import sys
import time
import uuid
from datetime import datetime
from pathlib import Path
from tempfile import TemporaryDirectory

import cv2
import numpy as np


ROOT = Path(os.environ.get("ROADHEAT_DATA", r"F:\Universitet\walking-yolo-project\unity_data"))
IDENTITY = np.eye(2, 3, dtype=np.float64)
COLUMNS = ("frame valid m00 m01 tx m10 m11 ty inliers checks before_px after_px "
           "far_checks far_before_px far_after_px").split()


def gray_at_size(image, size):
    small = cv2.resize(image, size, interpolation=cv2.INTER_AREA)
    return cv2.cvtColor(small, cv2.COLOR_BGR2GRAY) if small.ndim == 3 else small


def read_image(path, mode):
    image = cv2.imdecode(np.fromfile(path, np.uint8), mode)
    if image is None:
        raise ValueError(f"Cannot read image: {path}")
    return image


def source_interval(meta, mode, start, duration):
    first, count = meta["startFrame"], meta["frames"]
    if mode == "full":
        return (first, count) if first == 0 and count == meta["sourceFrames"] else None
    test_first = round(start * meta["fps"])
    test_count = max(1, round(duration * meta["fps"]))
    if first <= test_first and test_first + test_count <= first + count:
        return test_first, test_count
    return None


def select_run(args):
    root = args.root.expanduser().resolve()
    if args.run:
        dirs = [args.run.expanduser().resolve()]
    elif root.is_dir():
        dirs = [item for item in root.iterdir() if item.is_dir()]
    else:
        raise ValueError(f"Cannot find {root}. Pass --root with your unity_data folder.")
    candidates = []
    for folder in dirs:
        log = folder / "run.json"
        if not (log.is_file() and (folder/"tracks.csv").is_file() and (folder/"reference.png").is_file()):
            continue
        meta = json.loads(log.read_text(encoding="utf-8-sig"))
        if meta.get("status") != "completed" or meta.get("schema") != 1:
            continue
        if not args.run and Path(meta["source"]).stem.casefold() != "c0027":
            continue
        interval = source_interval(meta, args.mode, args.start, args.duration)
        if interval:
            exact = interval == (meta["startFrame"], meta["frames"])
            candidates.append((exact, log.stat().st_mtime_ns, folder, meta, interval))
    if not candidates:
        raise ValueError("No completed RoadHeat export with tracks.csv covers this interval. "
                         "For 01:00-01:30 use 01_TEST.cmd; for the whole recording use an existing "
                         "02_FULL export, or create one if only an annotated MP4 exists.")
    _, _, folder, meta, interval = max(candidates, key=lambda x: (x[0], x[1]))
    return folder, meta, interval


def bridge_mask(size):
    """Station facades, selected fixed structures, both curbs and road paint in C0027."""
    w, h = size
    scale = np.array([w/1920, h/1080])
    mask = np.zeros((h,w),np.uint8)
    def coords(points):
        return np.rint(np.array(points)*scale).astype(np.int32)
    for x0,y0,x1,y1 in [(35,42,970,201),(987,64,1218,188),(1656,30,1756,125),(1850,36,1914,155)]:
        a,b = coords([(x0,y0),(x1,y1)])
        cv2.rectangle(mask,a,b,255,-1)
    for strip,thickness in [
        ([(1,544),(460,448),(950,356),(1260,300)],43),
        ([(683,1078),(1009,800),(1256,600),(1428,450),(1590,300)],50),
        ([(1628,1078),(1664,760),(1702,470),(1720,356)],35),
        ([(1,655),(478,514),(920,391),(1300,309)],38),
        ([(5,902),(530,643),(895,467),(1220,327)],42)]:
        cv2.polylines(mask,[coords(strip)],False,255,max(2,round(thickness*scale[0])))
    return mask


def exclude_reference_people(mask, csv_path, ref_frame, scale):
    height, width = mask.shape
    with csv_path.open(encoding="utf-8-sig", newline="") as file:
        for row in csv.DictReader(file):
            number = int(row["frame"])
            if number > ref_frame:
                break  # export_unity writes ascending source frame numbers
            if number == ref_frame:
                p = np.array([float(row[k]) for k in ("left","top","right","bottom")])
                x0,y0,x1,y1 = np.rint(p * np.tile(scale,2)).astype(int)
                cv2.rectangle(mask,(max(0,x0-3),max(0,y0-3)),(min(width-1,x1+3),min(height-1,y1+3)),0,-1)


def feature_points(gray, mask):
    h,w = gray.shape
    points, tests = [], []
    for gy in range(5):
        for gx in range(8):
            l,r = gx*w//8, (gx+1)*w//8
            t,b = gy*h//5, (gy+1)*h//5
            roi = mask[t:b,l:r]
            if cv2.countNonZero(roi) < 16:
                continue
            found = cv2.goodFeaturesToTrack(gray[t:b,l:r], 15, .012, max(4,w/160), mask=roi, blockSize=5)
            if found is None:
                continue
            for idx, p in enumerate(found[:,0]):
                points.append(p + (l,t))
                tests.append(idx % 4 == 2)  # fixed, spatially distributed holdout, never used to fit
    if sum(tests)<6 or len(points)-sum(tests)<16:
        raise ValueError("Too few fixed landmarks. Check reference.png or use --mask with stable high-contrast objects.")
    return np.array(points,np.float32).reshape(-1,1,2), np.array(tests,dtype=bool)


class Register:
    def __init__(self, reference, allowed, width):
        self.h,self.w = reference.shape[:2]
        self.size=(min(width,self.w),max(1,round(self.h*min(width,self.w)/self.w)))
        self.scale=np.array(self.size)/[self.w,self.h]
        self.ref = gray_at_size(reference,self.size)
        self.seeds,self.holdout=feature_points(self.ref,allowed)
        # OpenCV resizing maps pixel centres with a half-pixel origin offset.
        sx,sy=self.scale
        self.to_work=np.array([[sx,0,(sx-1)/2],[0,sy,(sy-1)/2],[0,0,1]],float)
        self.to_full=np.linalg.inv(self.to_work)
        self.flow=dict(winSize=(21,21),maxLevel=3,criteria=(cv2.TERM_CRITERIA_EPS|cv2.TERM_CRITERIA_COUNT,22,.025))

    def measure(self, frame):
        curr=gray_at_size(frame,self.size)
        q,status,err=cv2.calcOpticalFlowPyrLK(self.ref,curr,self.seeds,None,**self.flow)
        if q is None or status is None:
            return None
        back,reverse,_=cv2.calcOpticalFlowPyrLK(curr,self.ref,q,None,**self.flow)
        if back is None or reverse is None:
            return None
        src=q[:,0]; ref=self.seeds[:,0]
        good=(status.ravel()!=0)&(reverse.ravel()!=0)&(err.ravel()<27)
        good &= np.isfinite(src).all(axis=1)&(np.linalg.norm(back[:,0]-ref,axis=1)<1.0)
        good &= ((src>=0)&(src<self.size)).all(axis=1)
        train=good & ~self.holdout
        valid=good & self.holdout
        if train.sum()<14 or valid.sum()<5:
            return None
        model,inliers=cv2.estimateAffinePartial2D(src[train],ref[train],method=cv2.RANSAC,
                             ransacReprojThreshold=1.5,maxIters=1000,confidence=.995,refineIters=10)
        if model is None or inliers is None or not np.isfinite(model).all():
            return None
        support=ref[train][inliers.ravel()!=0]
        if len(support)<12 or len(support)<.55*train.sum():
            return None
        spread=np.ptp(support,axis=0)/self.size
        if spread[0]<.28 or spread[1]<.14:
            return None
        physical_scale=np.linalg.norm(model[0,:2])
        center=np.array(self.size)*.5
        if not .90<physical_scale<1.10 or abs(math.degrees(math.atan2(model[1,0],model[0,0])))>9:
            return None
        if np.linalg.norm(model[:,:2]@center+model[:,2]-center)>.12*np.linalg.norm(self.size):
            return None
        observed=src[valid]; target=ref[valid]
        corrected=observed @ model[:,:2].T + model[:,2]
        before=np.linalg.norm((observed-target)/self.scale,axis=1)
        after=np.linalg.norm((corrected-target)/self.scale,axis=1)
        # Keep all forward/backward-consistent holdouts, including residual outliers.
        if np.median(after)>3.5 or np.mean(after<=4.0)<.60:
            return None
        frac=target/np.array(self.size)
        far=(frac[:,0]>.48)&(frac[:,0]<.89)&(frac[:,1]>.19)&(frac[:,1]<.42)
        far_b=far_a=None
        if far.sum()>=3:
            far_b,far_a=map(float,(np.median(before[far]),np.median(after[far])))
            if far_a>4.0:  # an inconsistent fit at the far crossing is unhelpful to this study
                return None
        full=(self.to_full @ np.vstack([model,[0,0,1]]) @ self.to_work)[:2]
        check_points=(target[after<=2.0]+.5)/self.scale-.5
        quality=(len(support),len(after),float(np.median(before)),float(np.median(after)),
                 int(far.sum()),far_b,far_a)
        return full,quality,check_points


def check_still(path, reference, moving, matrix, frame, check_points, bridge):
    h,w=reference.shape[:2]
    corrected=cv2.warpAffine(moving,matrix,(w,h),flags=cv2.INTER_LINEAR)
    x0,y0,x1,y1=(.48,.13,.90,.44) if bridge else (.2,.15,.8,.68)
    x0,y0,x1,y1=int(w*x0),int(h*y0),int(w*x1),int(h*y1)
    visible=check_points[(check_points[:,0]>=x0)&(check_points[:,0]<x1)&
                         (check_points[:,1]>=y0)&(check_points[:,1]<y1)].copy()
    targets=[(.36,.54),(.80,.55)]
    markers=[]
    for u,v in targets:
        aim=np.array([x0+u*(x1-x0),y0+v*(y1-y0)])
        if len(visible):
            point=visible[np.argmin(np.linalg.norm(visible-aim,axis=1))]
            visible=visible[np.linalg.norm(visible-point,axis=1)>.105*(x1-x0)]
        else:
            point=aim
        markers.append((point-[x0,y0])/[x1-x0,y1-y0])
    panels=[]
    for source,label in [(reference,"Reference"),(moving,"Raw"),(corrected,"Aligned")]:
        cut=source[y0:y1,x0:x1]
        thumb=cv2.resize(cut,(480,max(1,round(480*cut.shape[0]/cut.shape[1]))))
        # Two identical crosshairs for a visual comparison of the surrounding fixed edges.
        th,tw=thumb.shape[:2]
        for x,y in markers:
            pt=(round(tw*x),round(th*y))
            cv2.drawMarker(thumb,pt,(18,24,28),cv2.MARKER_CROSS,21,3)
            cv2.drawMarker(thumb,pt,(34,215,255),cv2.MARKER_CROSS,21,1)
        canvas=cv2.copyMakeBorder(thumb,34,0,0,0,cv2.BORDER_CONSTANT,value=(32,26,17))
        cv2.putText(canvas,label,(12,23),cv2.FONT_HERSHEY_SIMPLEX,.62,(240,240,240),1,cv2.LINE_AA)
        panels.append(canvas)
    contact=np.concatenate(panels,axis=1)
    contact=cv2.copyMakeBorder(contact,0,34,0,0,cv2.BORDER_CONSTANT,value=(32,26,17))
    cv2.putText(contact,f"Source frame {frame}  |  Compare the same curb or painted line at the fixed crosshairs.",
                (12,contact.shape[0]-11),cv2.FONT_HERSHEY_SIMPLEX,.55,(225,225,225),1,cv2.LINE_AA)
    ok,encoded=cv2.imencode(".jpg",contact,[cv2.IMWRITE_JPEG_QUALITY,94])
    if not ok:
        raise IOError("Cannot write the diagnostic image")
    encoded.tofile(path)


def position(cap, number):
    if not cap.set(cv2.CAP_PROP_POS_FRAMES,number) or abs(cap.get(cv2.CAP_PROP_POS_FRAMES)-number)>.5:
        raise ValueError(f"Cannot seek to source frame {number}")


def register_run(args):
    folder,meta,(first,count)=select_run(args)
    video=args.video or Path(meta["source"])
    if not video.is_file():
        raise FileNotFoundError(f"Cannot find {video}. Use --video with the path to the same original recording.")
    cv2.setNumThreads(max(1,min(4,os.cpu_count() or 1)))
    cv2.setRNGSeed(7)
    reference=read_image(folder/"reference.png",cv2.IMREAD_COLOR)
    w,h,anchor=meta["width"],meta["height"],meta["referenceFrame"]
    if reference.shape[:2]!=(h,w):
        raise ValueError("reference.png dimensions differ from run.json")
    width=min(args.width,w)
    size=(width,max(1,round(h*width/w)))
    is_bridge=Path(meta["source"]).stem.casefold()=="c0027" and (w,h)==(1920,1080)
    if args.mask:
        raw_mask=read_image(args.mask,cv2.IMREAD_GRAYSCALE)
        if raw_mask.shape!=(h,w):
            raise ValueError("--mask must have the same size as reference.png")
        allowed=(cv2.resize(raw_mask,size,interpolation=cv2.INTER_NEAREST)>127).astype(np.uint8)*255
    elif is_bridge:
        allowed=bridge_mask(size)
    else:
        allowed=np.full((size[1],size[0]),255,np.uint8)
    exclude_reference_people(allowed,folder/"tracks.csv",anchor,np.array(size)/[w,h])
    matcher=Register(reference,allowed,width)
    cap=cv2.VideoCapture(str(video))
    version=uuid.uuid4().hex[:12]
    jobs=folder/"camera_motion"
    jobs.mkdir(exist_ok=True)
    dest=jobs/(datetime.now().strftime("%Y%m%d_%H%M%S_")+version)
    try:
        if not cap.isOpened() or abs(cap.get(cv2.CAP_PROP_FPS)-meta["fps"])>.02:
            raise ValueError("Cannot open the original video with the FPS in run.json")
        if abs(cap.get(cv2.CAP_PROP_FRAME_COUNT)-meta["sourceFrames"])>1:
            raise ValueError("Video length differs from the original RoadHeat export")
        position(cap,anchor)
        ok,anchor_image=cap.read()
        if not ok or anchor_image.shape!=reference.shape:
            raise ValueError("Cannot verify the reference frame in this recording")
        if cv2.absdiff(gray_at_size(anchor_image,(192,108)),gray_at_size(reference,(192,108))).mean()>4:
            raise ValueError("The reference image and the source frame do not match. Use the same original MP4.")
        position(cap,first)
        began=last=time.perf_counter()
        measured=[]; far_measured=[]; skipped=0; best=None; best_shift=-1
        print(f"Tracks: {folder}\nSource frames: {first} to {first+count-1} | reference: {anchor} | {count} frames",flush=True)
        with TemporaryDirectory(prefix=".work_",dir=jobs) as tmp:
            stage=Path(tmp)/"job"
            stage.mkdir()
            with (stage/"motion.csv").open("w",encoding="ascii",newline="") as out:
                rows=csv.writer(out,lineterminator="\n")
                rows.writerow(["ROADHEAT_WIND_1",meta["cameraKey"],w,h,meta["startFrame"],meta["frames"],anchor,first,count])
                rows.writerow(COLUMNS)
                for n in range(first,first+count):
                    ok,img=cap.read()
                    if not ok or img.shape!=reference.shape:
                        raise IOError(f"Could not decode original frame {n}")
                    if n==anchor:
                        result=IDENTITY,(0,0,0.,0.,0,None,None),None
                    else:
                        result=matcher.measure(img)
                    if result is None:
                        skipped+=1
                        rows.writerow([n,0,*([0]*8),"","",0,"",""])
                    else:
                        matrix,quality,check_points=result
                        rows.writerow([n,1,*[f"{v:.10g}" for v in matrix.flat],
                                       *[("" if v is None else round(v,4)) for v in quality]])
                        if n!=anchor:
                            measured.append(quality[2:4])
                            if quality[5] is not None:
                                far_measured.append(quality[5:7])
                            shift=quality[5] if quality[5] is not None else quality[2]
                            if shift>best_shift:
                                best_shift=shift
                                best=(img.copy(),matrix.copy(),n,check_points.copy())
                    now=time.perf_counter()
                    if n==first or now-last>=4 or n==first+count-1:
                        done=n-first+1
                        rate=done/max(.001,now-began)
                        print(f"{done}/{count} | {rate:.1f} FPS | ETA {(count-done)/rate/60:.1f} min | skipped {skipped}",flush=True)
                        last=now
            if not measured:
                raise ValueError("No non-reference frame could be registered. Check the source, static mask and time interval.")
            elapsed=time.perf_counter()-began
            median=np.median(measured,axis=0)
            stats={"source":str(video.resolve()),"rawRun":folder.name,"startFrame":first,"frames":count,
                   "referenceFrame":anchor,"framesAligned":count-skipped,"skippedFrames":skipped,
                   "coverage":(count-skipped)/count,"seconds":round(elapsed,2),
                   "framesPerSecond":round(count/elapsed,2),"workWidth":width,
                   "holdoutMedianBeforePx":float(median[0]),"holdoutMedianAfterPx":float(median[1]),
                   "farHoldoutFrames":len(far_measured),"farHoldoutMedianBeforeAfterPx":
                   np.median(far_measured,axis=0).tolist() if far_measured else None,
                   "comparisonFrame":best[2],"method":"each frame to the saved reference, similarity with RANSAC and held-out checks"}
            (stage/"wind_report.json").write_text(json.dumps(stats,indent=2,ensure_ascii=False),encoding="utf-8")
            check_still(stage/"wind_check.jpg",reference,*best,is_bridge)
            stage.rename(dest)
        # Keep the original latest.txt and tracks.csv. Only the wind scene reads this pointer.
        pointer=folder.parent/("wind_latest_"+version+".tmp")
        pointer.write_text(dest.relative_to(folder.parent).as_posix(),encoding="utf-8")
        os.replace(pointer,folder.parent/"wind_latest.txt")
        print(f"Aligned {count-skipped}/{count}. Holdout landmarks, median: {median[0]:.2f} -> {median[1]:.2f} original pixels.")
        if far_measured:
            a,b=stats["farHoldoutMedianBeforeAfterPx"]
            print(f"Far landmarks: {a:.2f} -> {b:.2f} px on {len(far_measured)} checked frames.")
        print(f"Measured speed: {count/elapsed:.1f} FPS. Approx full pass at this speed: {meta['sourceFrames']/(count/elapsed)/60:.1f} min.")
        print(f"Check image and report: {dest}\nOpen WindRoad.unity, press Play or Reload.",flush=True)
        if args.show_check and os.name=="nt":
            try: os.startfile(str(dest/"wind_check.jpg"))
            except OSError: pass
        return dest
    finally:
        cap.release()


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root",type=Path,default=ROOT)
    parser.add_argument("--run",type=Path,help="Specific completed raw export directory")
    parser.add_argument("--video",type=Path,help="Same original file, if it was moved")
    parser.add_argument("--mask",type=Path,help="Optional reference-sized PNG, white = fixed landmarks")
    parser.add_argument("--mode",choices=("test","full"),default="test")
    parser.add_argument("--start",type=float,default=60,help="Test start, in original seconds")
    parser.add_argument("--duration",type=float,default=30,help="Test length in seconds")
    parser.add_argument("--width",type=int,default=960,help="Working image width, default 960")
    parser.add_argument("--show-check",action="store_true",help="Open diagnostic comparison on Windows")
    args=parser.parse_args()
    if not math.isfinite(args.start) or args.start<0 or not math.isfinite(args.duration) or args.duration<=0 or args.width<160:
        parser.error("Use a nonnegative start, positive duration and width >= 160.")
    try:
        register_run(args)
    except KeyboardInterrupt:
        print("Interrupted. The previous dataset is still selected.",file=sys.stderr)
        sys.exit(130)
    except (OSError,ValueError,RuntimeError,cv2.error) as error:
        print(f"ERROR: {error}",file=sys.stderr)
        sys.exit(2)
