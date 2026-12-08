import UIKit
import RoomPlan
import simd

// RoomPlan runs in its own handheld scanner. Unity releases the camera first.
@available(iOS 16.0, *)
final class SJRoomController: UIViewController, RoomCaptureViewDelegate {
    let resultPath: String
    private var scanner: RoomCaptureView!
    private var done: UIButton!
    private var stopping = false
    private var finished = false
    init(path: String) { resultPath = path; super.init(nibName: nil, bundle: nil) }
    required init?(coder: NSCoder) { fatalError("init(coder:) not implemented") }
    override var supportedInterfaceOrientations: UIInterfaceOrientationMask { .landscapeLeft }
    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .black
        scanner = RoomCaptureView(frame: view.bounds)
        scanner.autoresizingMask = [.flexibleWidth,.flexibleHeight]
        scanner.delegate = self
        view.addSubview(scanner)
        done = UIButton(type:.system)
        done.setTitle("Finish scan", for:.normal)
        done.configuration = .filled()
        done.addTarget(self,action:#selector(stopScan),for:.touchUpInside)
        let cancel=UIButton(type:.system)
        cancel.setTitle("Cancel",for:.normal)
        cancel.configuration = .tinted()
        cancel.addTarget(self,action:#selector(cancelScan),for:.touchUpInside)
        let label=UILabel()
        label.text="SKUNKJAM  /  ROOM CAPTURE"
        label.textColor = .white
        label.font = .systemFont(ofSize:16,weight:.semibold)
        let bar=UIStackView(arrangedSubviews:[cancel,label,done])
        bar.axis = .horizontal; bar.alignment = .center; bar.spacing=18
        bar.backgroundColor=UIColor.black.withAlphaComponent(0.75)
        bar.isLayoutMarginsRelativeArrangement=true
        bar.layoutMargins=UIEdgeInsets(top:8,left:12,bottom:8,right:12)
        bar.layer.cornerRadius=16
        bar.translatesAutoresizingMaskIntoConstraints=false
        view.addSubview(bar)
        NSLayoutConstraint.activate([
            bar.centerXAnchor.constraint(equalTo:view.safeAreaLayoutGuide.centerXAnchor),
            bar.topAnchor.constraint(equalTo:view.safeAreaLayoutGuide.topAnchor,constant:8)
        ])
    }
    override func viewDidAppear(_ animated:Bool) {
        super.viewDidAppear(animated)
        scanner.captureSession.run(configuration:RoomCaptureSession.Configuration())
    }
    @objc private func stopScan() {
        if stopping || finished { return }
        stopping=true; done.isEnabled=false
        done.setTitle("Processing…",for:.normal)
        scanner.captureSession.stop()
    }
    @objc private func cancelScan() {
        if finished { return }
        finished=true
        scanner.captureSession.stop()
        write(["status":"cancelled","objects":[]])
        dismiss(animated:true)
    }
    func captureView(shouldPresent roomDataForProcessing: CapturedRoomData, error: Error?) -> Bool {
        if finished { return false }
        if let error=error { completeError(error.localizedDescription); return false }
        return true
    }
    func captureView(didPresent processedResult:CapturedRoom,error:Error?) {
        if finished { return }
        if let error=error { completeError(error.localizedDescription);return }
        var objects:[[String:Any]]=[]
        func add(_ type:String,_ d:SIMD3<Float>,_ t:simd_float4x4) {
            let cols=[t.columns.0,t.columns.1,t.columns.2,t.columns.3]
            let m=cols.flatMap{[$0.x,$0.y,$0.z,$0.w]}
            let dim=[d.x,d.y,d.z]
            if m.allSatisfy({$0.isFinite}) && dim.allSatisfy({$0.isFinite && $0>=0}) {
                objects.append(["category":type,"dimensions":dim,"matrix":m])
            }
        }
        for item in processedResult.objects { add(String(describing:item.category),item.dimensions,item.transform) }
        for item in processedResult.walls {add("wall",item.dimensions,item.transform)}
        for item in processedResult.doors {add("door",item.dimensions,item.transform)}
        for item in processedResult.windows {add("window",item.dimensions,item.transform)}
        finished=true
        write(["status":"ok","objects":objects])
        dismiss(animated:true)
    }
    private func completeError(_ message:String) {
        if finished {return}
        finished=true
        write(["status":"error","message":message,"objects":[]])
        dismiss(animated:true)
    }
    private func write(_ result:[String:Any]) {
        do {
            let data=try JSONSerialization.data(withJSONObject:result,options:[.prettyPrinted])
            try data.write(to:URL(fileURLWithPath:resultPath),options:.atomic)
        } catch { NSLog("[SkunkJam] RoomPlan write error: %@",error.localizedDescription) }
    }
}

@_cdecl("SkunkJamRoomPlanSupported")
public func SkunkJamRoomPlanSupported() -> Int32 {
    if #available(iOS 16.0, *), RoomCaptureSession.isSupported { return 1 }
    return 0
}
@_cdecl("SkunkJamStartRoomPlan")
public func SkunkJamStartRoomPlan(_ path:UnsafePointer<CChar>?) {
    guard let path=path else{return}
    let file=String(cString:path)
    DispatchQueue.main.async {
        if #available(iOS 16.0,*),RoomCaptureSession.isSupported {
            let windows=UIApplication.shared.connectedScenes.compactMap{$0 as? UIWindowScene}.flatMap{$0.windows}
            var presenter=windows.first(where:{$0.isKeyWindow})?.rootViewController
            while let next=presenter?.presentedViewController {presenter=next}
            if let presenter=presenter {
                let controller=SJRoomController(path:file)
                controller.modalPresentationStyle = .fullScreen
                presenter.present(controller,animated:true)
                return
            }
        }
        if let data=try? JSONSerialization.data(withJSONObject:["status":"error","message":"RoomPlan unavailable","objects":[]]) {
            try? data.write(to:URL(fileURLWithPath:file),options:.atomic)
        }
    }
}
