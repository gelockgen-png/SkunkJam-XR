import unittest
import numpy as np
import bridge

class GeometryTests(unittest.TestCase):
    def test_intersect(self):
        target=np.array([.12,.03,.75])
        origins=[np.array([-.12,0.,0.]),np.array([.12,0.,0.])]
        rays=[(o,(target-o)/np.linalg.norm(target-o)) for o in origins]
        np.testing.assert_allclose(bridge.triangulate(rays),target,atol=1e-8)

    def test_parallel_rejected(self):
        rays=[(np.zeros(3),np.array([0.,0.,1.])),(np.array([.1,0.,0.]),np.array([0.,0.,1.]))]
        self.assertIsNone(bridge.triangulate(rays))

    def test_wrong_side_rejected(self):
        target=np.array([0.,0.,-.8])
        origins=[np.array([-.12,0.,0.]),np.array([.12,0.,0.])]
        rays=[(o,(target-o)/np.linalg.norm(target-o)) for o in origins]
        rays[1]=(rays[1][0],-rays[1][1])
        self.assertIsNone(bridge.triangulate(rays))

    def test_blank_image(self):
        self.assertIsNone(bridge.ball_pixel(np.zeros((480,640,3),np.uint8)))

    def test_no_camera_frame(self):
        client=bridge.app.test_client()
        response=client.post("/frame",headers={"X-Tracking-Meta":"{}"},data=b"0")
        self.assertEqual(response.status_code,200)
        self.assertFalse(response.json["valid"])

if __name__=="__main__": unittest.main()
