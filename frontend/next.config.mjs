/** @type {import("next").NextConfig} */
const nextConfig = {
  async rewrites() {
    const apiOrigin = new URL(process.env.HARVESTBRIDGE_API_ORIGIN || "http://localhost:5100").origin;
    return [{ source: "/api/:path*", destination: `${apiOrigin}/api/:path*` }];
  },
};

export default nextConfig;
