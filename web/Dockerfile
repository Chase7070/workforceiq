FROM node:24-alpine AS build
WORKDIR /web
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
# Next.js fixes this address while it builds. It is the name of the service in compose.yaml.
ENV API_URL=http://api:8080
RUN npx next build && npm prune --omit=dev

FROM node:24-alpine
WORKDIR /web
ENV NODE_ENV=production API_URL=http://api:8080
COPY --from=build /web ./
USER node
EXPOSE 3000
CMD ["npx", "next", "start", "-H", "0.0.0.0", "-p", "3000"]
