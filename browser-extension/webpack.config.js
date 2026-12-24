const path = require('path');
const CopyPlugin = require('copy-webpack-plugin');

module.exports = {
  entry: {
    background: './src/background/background.ts',
    content: './src/content/content.ts',
    popup: './src/popup/popup.ts',
  },
  output: {
    path: path.resolve(__dirname, 'dist'),
    filename: '[name].js',
    clean: true,
  },
  resolve: {
    extensions: ['.ts', '.js'],
  },
  module: {
    rules: [
      {
        test: /\.ts$/,
        use: 'ts-loader',
        exclude: /node_modules/,
      },
    ],
  },
  plugins: [
    new CopyPlugin({
      patterns: [
        { from: 'manifest.json', to: 'manifest.json' },
        { from: 'src/popup/popup.html', to: 'popup.html' },
        { from: 'src/popup/popup.css', to: 'popup.css' },
        { from: 'icons', to: 'icons' },
        // The popup is drawn with the desktop app's own art, so the two cannot drift apart.
        ...['grain-*', 'screw-*', 'led-{housing,green,amber,red}'].map((name) => ({
          from: `${name}.png`,
          context: path.resolve(__dirname, '../src/AgentX.App/Assets/Hardware'),
          to: 'art/[name][ext]',
        })),
      ],
    }),
  ],
  optimization: {
    minimize: true,
  },
};