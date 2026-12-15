// v6.62 — o que o Estúdio usa do three.js e do three-vrm (o resto fica de fora do pacote).
// v6.64 — e o que a cidade 3D usa (pedestres animados, luzes, partículas, placas).
export {
  WebGLRenderer, Scene, PerspectiveCamera, DirectionalLight, AmbientLight, HemisphereLight, Group, Object3D, Box3, Vector3, MathUtils,
  SRGBColorSpace, Color, Fog, Mesh, PlaneGeometry, BoxGeometry, MeshBasicMaterial, MeshStandardMaterial, CanvasTexture, Sprite, SpriteMaterial,
  Points, PointsMaterial, BufferGeometry, BufferAttribute, AdditiveBlending, DoubleSide, AnimationMixer, LoopOnce, LoopRepeat,
  // v6.70 — estilo desenho animado (cores chapadas e contorno)
  MeshToonMaterial, NearestFilter, BackSide,
} from "three";
export { GLTFLoader } from "three/examples/jsm/loaders/GLTFLoader.js";
export { clone as cloneSkinned } from "three/examples/jsm/utils/SkeletonUtils.js";
export { VRMLoaderPlugin, VRMUtils } from "@pixiv/three-vrm";
// v6.65 — movimentos prontos no formato VRM Animation (.vrma, ex.: os gratuitos do VRoid)
export { VRMAnimationLoaderPlugin, createVRMAnimationClip, VRMLookAtQuaternionProxy } from "@pixiv/three-vrm-animation";
